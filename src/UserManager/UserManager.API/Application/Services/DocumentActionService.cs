using System.Data;
using System.Data.Common;
using DotNext;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Interfaces;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

/// <summary>招待受諾と登録済み本人の再確認が共有する文書操作の記録処理。</summary>
public sealed class DocumentActionService(UserDataSession db, DocumentStatusService statusService, IUserIdentityRepository identities)
{
    /// <summary>登録済み本人の操作を確定し、再送には保存済みの操作日時を返す。</summary>
    public Task<Result<DocumentActionsResponseDto>> RecordForUserAsync(
        string issuer, string uid, DateTime authenticatedAt, IReadOnlyList<DocumentActionSubmissionDto?>? actions,
        CancellationToken ct) => RecordForUserCoreAsync(issuer, uid, authenticatedAt, actions, ct, 2);

    private async Task<Result<DocumentActionsResponseDto>> RecordForUserCoreAsync(
        string issuer, string uid, DateTime authenticatedAt, IReadOnlyList<DocumentActionSubmissionDto?>? actions,
        CancellationToken ct, int retries)
    {
        if (Validate(actions) is not { Count: > 0 } submitted)
            return Reject<DocumentActionsResponseDto>(FirebaseAdminUserErrorKind.Validation, "invalid_document_actions");

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        var token = budget.Token;
        try
        {
            var identity = await identities.GetActiveFirebaseAsync(issuer, uid, token);
            if (identity is null)
                return Reject<DocumentActionsResponseDto>(FirebaseAdminUserErrorKind.NotFound, "document_user_not_found");

            await using var transaction = await db.BeginAsync(token, IsolationLevel.RepeatableRead);
            var user = await db.UserForUpdateAsync(identity.UserId, token);
            // 本人行のロック待機中に紐付けが失効していないかを再確認し、確定まで読み取りロックを保持する。
            var currentIdentity = await identities.GetActiveFirebaseAsync(issuer, uid, token);
            if (user is null || currentIdentity is null || currentIdentity.Id != identity.Id || currentIdentity.UserId != identity.UserId)
                return Reject<DocumentActionsResponseDto>(FirebaseAdminUserErrorKind.NotFound, "document_user_not_found");
            if (user.Status != UserStatuses.Active)
                return Reject<DocumentActionsResponseDto>(FirebaseAdminUserErrorKind.Forbidden, "document_user_inactive");
            if (user.SessionValidAfter is { } validAfter && authenticatedAt < validAfter)
                return Reject<DocumentActionsResponseDto>(FirebaseAdminUserErrorKind.Unauthorized, "authentication_required");

            var result = await StageLockedAsync(user.UserId, submitted, "Reconfirmation", allowReplay: true, token);
            if (!result.IsSuccessful)
                return Result.FromException<DocumentActionsResponseDto>(result.Error!);

            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return Result.FromValue(new DocumentActionsResponseDto(result.Value.Actions));
        }
        catch (DbUpdateConcurrencyException) when (retries > 0)
        {
            db.Clear();
            return await RecordForUserCoreAsync(issuer, uid, authenticatedAt, actions, ct, retries - 1);
        }
        catch (Exception error) when (error is DbException or DbUpdateException or TimeoutException or InvalidOperationException ||
                                      error is OperationCanceledException && !ct.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
            return Reject<DocumentActionsResponseDto>(FirebaseAdminUserErrorKind.Unavailable, "document_actions_unavailable");
        }
    }

    /// <summary>本人と文書をロックし、必要な操作の履歴を追加して UTC の記録日時を返す。</summary>
    /// <remarks>
    /// 呼び出し元が本人を特定し、新規登録では同じトランザクション内でユーザーを保存してから呼び出す。
    /// 呼び出し元が同じ DbContext で保存とコミットを行い、失敗時はトランザクション全体をロールバックする。
    /// </remarks>
    public async Task<Result<DateTime>> StageAsync(Guid userId, IReadOnlyList<DocumentActionSubmissionDto?>? actions,
        string source, CancellationToken ct)
    {
        if (!db.InTransaction)
            throw new InvalidOperationException("文書操作の記録には呼び出し元のトランザクションが必要です。");
        if (string.IsNullOrWhiteSpace(source) || source.Length > 64)
            throw new ArgumentException("記録元は 1〜64 文字で指定してください。", nameof(source));

        if (Validate(actions) is not { } submitted)
            return Reject<DateTime>(FirebaseAdminUserErrorKind.Validation, "invalid_document_actions");

        var user = await db.UserForUpdateAsync(userId, ct);
        if (user is null)
            return Reject<DateTime>(FirebaseAdminUserErrorKind.NotFound, "document_user_not_found");

        var result = await StageLockedAsync(userId, submitted, source, allowReplay: false, ct);
        return result.IsSuccessful ? Result.FromValue(result.Value.EvaluatedAt) : Result.FromException<DateTime>(result.Error!);
    }

    private static Dictionary<string, RequiredDocumentActionDto>? Validate(IReadOnlyList<DocumentActionSubmissionDto?>? actions)
    {
        if (actions is null || actions.Count > 2)
            return null;

        Dictionary<string, RequiredDocumentActionDto> submitted = new(StringComparer.Ordinal);
        foreach (var action in actions)
        {
            if (action is not { Version: > 0, Confirmed: true } ||
                (action.Kind, action.Action) is not (("Terms", "Agree") or ("Privacy", "Acknowledge")) ||
                !submitted.TryAdd(action.Kind, new(action.Kind, action.Version, action.Action)))
                return null;
        }

        return submitted;
    }

    private async Task<Result<StagedSubmission>> StageLockedAsync(Guid userId,
        Dictionary<string, RequiredDocumentActionDto> submitted, string source, bool allowReplay, CancellationToken ct)
    {
        // 本人、利用規約、プライバシーポリシーの順でロックし、待機後の DB 時刻で判定する。
        await UserManagementUnitOfWork.LockDocumentVersionAsync(db, "Terms", ct, shared: true);
        await UserManagementUnitOfWork.LockDocumentVersionAsync(db, "Privacy", ct, shared: true);

        var result = await statusService.GetAsync(userId, ct);
        if (!result.IsSuccessful)
            return Result.FromException<StagedSubmission>(result.Error!);

        var status = result.Value;
        db.RequireBefore(status.NextEffectiveAt);
        if (status.Terms.CurrentVersion is null || status.Privacy.CurrentVersion is null)
            return Reject<StagedSubmission>(FirebaseAdminUserErrorKind.Unavailable, "document_status_unavailable");

        var required = DocumentStatusService.GetRequiredActions(status);
        if (submitted.Values.Except(required).Any())
        {
            if (allowReplay && await FindRecordedActionsAsync(userId, submitted, ct) is { } recorded)
                return Result.FromValue(new StagedSubmission(status.EvaluatedAt, recorded));
            return Reject<StagedSubmission>(FirebaseAdminUserErrorKind.Conflict, "document_actions_changed");
        }

        if (submitted.Count != required.Count)
            return Reject<StagedSubmission>(FirebaseAdminUserErrorKind.Validation, "invalid_document_actions");

        db.DocumentActions.AddRange(required.Select(action => new DocumentAction
        {
            UserId = userId, Kind = action.Kind, Version = action.Version, Action = action.Action,
            ActedAt = status.EvaluatedAt, Source = source
        }));
        var actions = required.Select(action => new RecordedDocumentActionDto(
            action.Kind, action.Version, action.Action, status.EvaluatedAt)).ToArray();
        return Result.FromValue(new StagedSubmission(status.EvaluatedAt, actions));
    }

    private async Task<IReadOnlyList<RecordedDocumentActionDto>?> FindRecordedActionsAsync(Guid userId,
        Dictionary<string, RequiredDocumentActionDto> submitted, CancellationToken ct)
    {
        var termsVersion = submitted.GetValueOrDefault("Terms")?.Version;
        var privacyVersion = submitted.GetValueOrDefault("Privacy")?.Version;
        var recorded = (await db.QueryAsync((DocumentAction action) => action.UserId == userId &&
            (action.Kind == "Terms" && action.Version == termsVersion ||
             action.Kind == "Privacy" && action.Version == privacyVersion), ct))
            .OrderByDescending(action => action.Kind)
            .Select(action => new RecordedDocumentActionDto(action.Kind, action.Version, action.Action, action.ActedAt))
            .ToList();

        return recorded.Count == submitted.Count && recorded.All(action => submitted[action.Kind].Action == action.Action)
            ? recorded : null;
    }

    private static Result<T> Reject<T>(FirebaseAdminUserErrorKind kind, string code) =>
        Result.FromException<T>(new FirebaseAdminUserError(kind, code));

    private sealed record StagedSubmission(DateTime EvaluatedAt, IReadOnlyList<RecordedDocumentActionDto> Actions);
}
