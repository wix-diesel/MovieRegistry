using System.Data.Common;
using System.Text.Json;
using System.Transactions;
using DotNext;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Application.Errors;
using UserManager.API.Infrastructures.Repository;
using Action = UserManager.API.Domain.Entities.ClaimsSyncActions;

namespace UserManager.API.Application.Services;

internal sealed class ClaimsSyncService(
    IClaimsSyncPersistence repository,
    IFirebaseUserAdmin firebase,
    string issuer,
    TimeProvider clock,
    ILogger<ClaimsSyncService> logger) : IClaimsSyncService
{
    private static readonly Action[] ActionOrder = [Action.Disable, Action.Claims, Action.Revoke, Action.Enable];
    private static readonly int[] RetryMinutes = [1, 5, 30, 360];

    /// <inheritdoc />
    public async Task<Result<ClaimsSyncOutcome>> SyncAsync(Guid userId, bool force = false, CancellationToken ct = default)
    {
        if (Transaction.Current is not null)
            return Result.FromException<ClaimsSyncOutcome>(
                new InvalidOperationException("同期は業務トランザクションの確定後に実行してください。"));

        try
        {
            await using var session = repository.CreateSession();
            await session.OpenAsync(ct);
            var target = await session.ReadAsync(userId, ct);
            if (Skip(target, force) is { } skip)
                return Result.FromValue(skip);

            var identity = target!.Identity;
            if (identity is null || identity.Issuer != issuer || string.IsNullOrWhiteSpace(identity.ExternalUserId))
            {
                BeginAttempt(target.State);
                return Result.FromValue(await FinishAsync(session, target, ClaimsSyncOutcome.Error, "InvalidBinding", ct));
            }

            if (!await session.TryLockAsync(issuer, identity.ExternalUserId, ct))
                return Result.FromValue(ClaimsSyncOutcome.Busy);

            target = await session.ReadAsync(userId, ct);
            if (Skip(target, force) is { } lockedSkip)
                return Result.FromValue(lockedSkip);
            if (target!.Identity is not { } current || current.Id != identity.Id || current.Issuer != issuer
                || current.ExternalUserId != identity.ExternalUserId)
                return Result.FromValue(ClaimsSyncOutcome.Superseded);

            return Result.FromValue(await ReconcileAsync(session, target, current.ExternalUserId, ct));
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or InvalidOperationException or TimeoutException)
        {
            ct.ThrowIfCancellationRequested();
            logger.LogWarning("Claims 同期の DB 処理に失敗しました。");
            return Result.FromException<ClaimsSyncOutcome>(new InvalidOperationException("Claims 同期の DB 処理に失敗しました。"));
        }
    }

    private ClaimsSyncOutcome? Skip(ClaimsSyncTarget? target, bool force)
    {
        if (target is null || (!force && target.State.Status == ClaimsSyncStatuses.Synced
            && target.State.SyncedVersion == target.State.DesiredVersion && target.State.PendingActions == Action.None))
            return ClaimsSyncOutcome.NoWork;
        if (!force && target.State.NextAttemptAt > clock.GetUtcNow().UtcDateTime)
            return ClaimsSyncOutcome.Deferred;
        return null;
    }

    private async Task<ClaimsSyncOutcome> ReconcileAsync(
        IClaimsSyncSession session, ClaimsSyncTarget target, string uid, CancellationToken ct)
    {
        var state = target.State;
        var user = target.User;
        var wasUnknown = state.Status == ClaimsSyncStatuses.Unknown;
        BeginAttempt(state);

        if (user.Role is not (AppRoles.User or AppRoles.Writer or AppRoles.Admin)
            || user.Status is not (UserStatuses.Active or UserStatuses.Pending or UserStatuses.Invited
                or UserStatuses.PendingApproval or UserStatuses.PendingActivation or UserStatuses.Suspended or UserStatuses.Deleted)
            || (state.PendingActions.HasFlag(Action.Revoke) && user.SessionValidAfter is null))
            return await FinishAsync(session, target, ClaimsSyncOutcome.Error, "InvalidTarget", ct);

        var claims = new Dictionary<string, object>
        {
            ["app_user_id"] = user.UserId.ToString("D"),
            ["claims_version"] = state.DesiredVersion,
        };
        if (user.Status == UserStatuses.Active || target.ResumeRequested)
            claims["role"] = user.Role;

        var required = Action.Claims;
        if (user.Status is UserStatuses.Suspended or UserStatuses.Deleted)
            required |= Action.Disable;
        else if (target.ResumeRequested ||
                 state.PendingActions.HasFlag(Action.Enable) && user.Status is UserStatuses.Active or UserStatuses.PendingActivation)
            required |= Action.Enable;

        var cutoff = user.SessionValidAfter is { } sessionValidAfter
            ? new DateTimeOffset(DateTime.SpecifyKind(sessionValidAfter, DateTimeKind.Utc))
            : (DateTimeOffset?)null;
        if (cutoff.HasValue)
            required |= Action.Revoke;
        state.PendingActions = required;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(12));
        var observed = await ReadAsync(uid, budget.Token, ct, retry: true);
        if (!observed.IsSuccessful)
        {
            var failure = Failure(observed.Error);
            return await FinishAsync(session, target, wasUnknown ? ClaimsSyncOutcome.Unknown : ClaimsSyncOutcome.Error,
                $"Read_{failure}", ct);
        }

        foreach (var action in ActionOrder)
        {
            if (!required.HasFlag(action))
                continue;

            if (!Matches(observed.Value, action, claims, cutoff))
            {
                // 呼び出し直前に未確認状態を確定し、キャンセルやプロセス停止後も再照合できるようにする。
                state.Status = ClaimsSyncStatuses.Unknown;
                state.LastErrorCode = $"InFlight_{action}";
                if (!await session.SaveAsync(target, ct))
                    return ClaimsSyncOutcome.Superseded;

                await session.BeginFirebaseWriteAsync(state.DesiredVersion, ct);
                var write = await WriteAsync(uid, action, claims, cutoff, budget.Token, ct);
                if (write.IsSuccessful || Failure(write.Error) != FirebaseAdminFailure.Unavailable)
                    await session.EndFirebaseWriteAsync(ct);
                if (!write.IsSuccessful || !write.Value)
                {
                    var failure = Failure(write.Error);
                    var outcome = failure == FirebaseAdminFailure.Unavailable ? ClaimsSyncOutcome.Unknown : ClaimsSyncOutcome.Error;
                    return await FinishAsync(session, target, outcome, $"{action}_{failure}", ct);
                }

                observed = await ReadAsync(uid, budget.Token, ct, retry: false);
                if (!observed.IsSuccessful || !Matches(observed.Value, action, claims, cutoff))
                    return await FinishAsync(session, target, ClaimsSyncOutcome.Unknown, $"ReadBack_{action}", ct);
            }

            state.PendingActions &= ~action;
        }

        // 最後の観測で先行操作の結果が変わっていれば、完了扱いせず全目標を再照合する。
        foreach (var action in ActionOrder)
            if (required.HasFlag(action) && !Matches(observed.Value, action, claims, cutoff))
                state.PendingActions |= action;
        return state.PendingActions == Action.None
            ? await FinishAsync(session, target, ClaimsSyncOutcome.Synced, null, ct)
            : await FinishAsync(session, target, ClaimsSyncOutcome.Unknown, "ReadBack_Drift", ct);
    }

    private void BeginAttempt(ClaimsSyncState state)
    {
        var delay = RetryMinutes[Math.Min(state.AttemptCount, RetryMinutes.Length - 1)];
        if (state.AttemptCount < int.MaxValue)
            state.AttemptCount++;
        state.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        state.LastAttemptAt = state.UpdatedAt;
        state.NextAttemptAt = state.UpdatedAt.AddMinutes(delay).AddSeconds(Random.Shared.Next(0, 16));
    }

    private async Task<ClaimsSyncOutcome> FinishAsync(
        IClaimsSyncSession session, ClaimsSyncTarget target, ClaimsSyncOutcome outcome, string? error, CancellationToken ct)
    {
        var state = target.State;
        state.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        state.LastErrorCode = error;
        state.Status = outcome switch
        {
            ClaimsSyncOutcome.Synced => ClaimsSyncStatuses.Synced,
            ClaimsSyncOutcome.Unknown => ClaimsSyncStatuses.Unknown,
            _ => ClaimsSyncStatuses.Error,
        };
        if (outcome == ClaimsSyncOutcome.Synced)
        {
            state.SyncedVersion = state.DesiredVersion;
            state.AttemptCount = 0;
            state.NextAttemptAt = null;
        }

        if (!await session.SaveAsync(target, ct))
            return ClaimsSyncOutcome.Superseded;
        if (error is not null)
            logger.LogWarning("Claims 同期の完了を確認できませんでした。Code={Code}", error);
        return outcome;
    }

    private async Task<Result<FirebaseUserSnapshot>> ReadAsync(string uid, CancellationToken budget, CancellationToken ct, bool retry)
    {
        try
        {
            var result = await firebase.GetUserAsync(uid, budget);
            if (retry && !result.IsSuccessful && Failure(result.Error) == FirebaseAdminFailure.Unavailable)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(100, 251)), budget);
                result = await firebase.GetUserAsync(uid, budget);
            }

            return result.IsSuccessful && result.Value.Uid != uid
                ? Result.FromException<FirebaseUserSnapshot>(new FirebaseAdminOperationException(FirebaseAdminFailure.Unavailable))
                : result;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && budget.IsCancellationRequested)
        {
            return Result.FromException<FirebaseUserSnapshot>(new FirebaseAdminOperationException(FirebaseAdminFailure.Unavailable));
        }
    }

    private async Task<Result<bool>> WriteAsync(string uid, Action action, Dictionary<string, object> claims,
        DateTimeOffset? cutoff, CancellationToken budget, CancellationToken ct)
    {
        try
        {
            budget.ThrowIfCancellationRequested();
            // Firebase の秒単位の失効時刻が DB の固定目標に達するまで、呼び出しを待つ。
            if (action == Action.Revoke && cutoff is { } validAfter)
            {
                for (var delay = validAfter - clock.GetUtcNow(); delay > TimeSpan.Zero; delay = validAfter - clock.GetUtcNow())
                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(delay.TotalMilliseconds)), budget);
            }

            return await (action switch
            {
                Action.Disable => firebase.SetDisabledAsync(uid, true, budget),
                Action.Enable => firebase.SetDisabledAsync(uid, false, budget),
                Action.Revoke => firebase.RevokeRefreshTokensAsync(uid, budget),
                _ => firebase.SetCustomClaimsAsync(uid, claims, budget),
            });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && budget.IsCancellationRequested)
        {
            return Result.FromException<bool>(new FirebaseAdminOperationException(FirebaseAdminFailure.Unavailable));
        }
    }

    private static FirebaseAdminFailure Failure(Exception? error) =>
        error is FirebaseAdminOperationException safe ? safe.Failure : FirebaseAdminFailure.Unavailable;

    private static bool Matches(FirebaseUserSnapshot snapshot, Action action, Dictionary<string, object> claims, DateTimeOffset? cutoff) =>
        action switch
        {
            Action.Disable => snapshot.Disabled,
            Action.Enable => !snapshot.Disabled,
            Action.Revoke => snapshot.TokensValidAfter >= cutoff,
            _ => snapshot.CustomClaims.Count == claims.Count && claims.All(claim =>
                snapshot.CustomClaims.TryGetValue(claim.Key, out var actual) && ClaimMatches(claim.Value, actual)),
        };

    private static bool ClaimMatches(object expected, object actual) => (expected, actual) switch
    {
        (long value, long number) => value == number,
        (long value, int number) => value == number,
        (long value, JsonElement { ValueKind: JsonValueKind.Number } json) => json.TryGetInt64(out var number) && value == number,
        (string value, string text) => value == text,
        _ => false,
    };
}
