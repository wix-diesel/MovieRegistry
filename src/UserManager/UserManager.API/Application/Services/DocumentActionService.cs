using DotNext;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Application.Errors;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

/// <summary>招待受諾と登録済み本人の再確認が共有する文書操作の記録処理。</summary>
public sealed class DocumentActionService(UserDbContext db, DocumentStatusService statusService)
{
    /// <summary>本人と文書をロックし、必要な操作の履歴を追加して UTC の記録日時を返す。</summary>
    /// <remarks>
    /// 呼び出し元が本人を特定し、新規登録では同じトランザクション内でユーザーを保存してから呼び出す。
    /// 呼び出し元が同じ DbContext で保存とコミットを行い、失敗時はトランザクション全体をロールバックする。
    /// </remarks>
    public async Task<Result<DateTime>> StageAsync(Guid userId, IReadOnlyList<DocumentActionSubmissionDto?>? actions,
        string source, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("文書操作の記録には呼び出し元のトランザクションが必要です。");
        if (string.IsNullOrWhiteSpace(source) || source.Length > 64)
            throw new ArgumentException("記録元は 1〜64 文字で指定してください。", nameof(source));

        if (actions is null || actions.Count > 2)
            return Reject(FirebaseAdminUserErrorKind.Validation, "invalid_document_actions");

        Dictionary<string, RequiredDocumentActionDto> submitted = new(StringComparer.Ordinal);
        foreach (var action in actions)
        {
            if (action is not { Version: > 0, Confirmed: true } ||
                (action.Kind, action.Action) is not (("Terms", "Agree") or ("Privacy", "Acknowledge")) ||
                !submitted.TryAdd(action.Kind, new(action.Kind, action.Version, action.Action)))
                return Reject(FirebaseAdminUserErrorKind.Validation, "invalid_document_actions");
        }

        // 本人の行、利用規約、プライバシーポリシーの順に取り、待機後の DB 時刻で判定する。
        var user = await db.UserForUpdate(userId).AsNoTracking().SingleOrDefaultAsync(ct);
        if (user is null)
            return Reject(FirebaseAdminUserErrorKind.NotFound, "document_user_not_found");
        await UserManagementUnitOfWork.LockDocumentVersionAsync(db, "Terms", ct, shared: true);
        await UserManagementUnitOfWork.LockDocumentVersionAsync(db, "Privacy", ct, shared: true);

        var result = await statusService.GetAsync(userId, ct);
        if (!result.IsSuccessful)
            return Result.FromException<DateTime>(result.Error!);

        var status = result.Value;
        if (status.Terms.CurrentVersion is null || status.Privacy.CurrentVersion is null)
            return Reject(FirebaseAdminUserErrorKind.Unavailable, "document_status_unavailable");

        var required = DocumentStatusService.GetRequiredActions(status);
        if (submitted.Values.Except(required).Any())
            return Reject(FirebaseAdminUserErrorKind.Conflict, "document_actions_changed");
        if (submitted.Count != required.Count)
            return Reject(FirebaseAdminUserErrorKind.Validation, "invalid_document_actions");

        db.DocumentActions.AddRange(required.Select(action => new DocumentAction
        {
            UserId = userId, Kind = action.Kind, Version = action.Version, Action = action.Action,
            ActedAt = status.EvaluatedAt, Source = source
        }));
        return Result.FromValue(status.EvaluatedAt);
    }

    private static Result<DateTime> Reject(FirebaseAdminUserErrorKind kind, string code) =>
        Result.FromException<DateTime>(new FirebaseAdminUserError(kind, code));
}
