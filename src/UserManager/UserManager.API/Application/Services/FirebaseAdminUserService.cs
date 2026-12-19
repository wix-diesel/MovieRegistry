using System.Data.Common;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using DotNext;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Mappers;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

/// <summary>Firebase 管理経路で DB 正本のロール・利用状態と同期予定を管理する。</summary>
public sealed class FirebaseAdminUserService(
    UserDbContext db, UserManagementUnitOfWork unitOfWork, IClaimsSyncService claimsSync,
    AdminUserMapper mapper, TimeProvider clock, ILogger<FirebaseAdminUserService> logger)
{
    internal const long MaxClaimsVersion = 9_007_199_254_740_991;

    /// <summary>管理者に一覧、サマリと各ユーザーの同期状態を返し、閲覧を監査する。</summary>
    public Task<Result<AdminUserListResponseDto>> GetUsersAsync(ClaimsPrincipal principal, int page, int pageSize, CancellationToken ct)
        => ReadAsync(async () =>
        {
            page = Math.Max(1, page);
            pageSize = pageSize < 1 ? 20 : Math.Min(pageSize, 100);
            var users = db.Users.AsNoTracking();
            var total = await users.CountAsync(ct);
            var threshold = clock.GetUtcNow().UtcDateTime.AddMonths(-1);
            var active = await users.CountAsync(u => u.Status == UserStatuses.Active && u.LastLoginAt >= threshold, ct);
            var pending = await users.CountAsync(u => u.Status == UserStatuses.Pending, ct);
            var offset = (long)(page - 1) * pageSize;

            var items = offset >= total ? [] : await UsersWithSync()
                .OrderByDescending(row => row.User.CreatedAt)
                .ThenBy(row => row.User.UserId)
                .Skip((int)offset).Take(pageSize).ToListAsync(ct);

            db.UserAuditLogs.Add(Audit(VerifiedActorId(principal), Guid.Empty, UserAuditActions.List));
            await db.SaveChangesAsync(ct);
            return Result.FromValue(new AdminUserListResponseDto
            {
                Summary = new AdminUserSummaryDto { TotalCount = total, ActiveCount = active, PendingCount = pending },
                Items = items.Select(ToListItem).ToList(),
                Page = page, PageSize = pageSize, TotalItems = total
            });
        }, ct);

    /// <summary>ロール、同期予定と操作受付を確定し、確定後に Firebase への反映を試行する。</summary>
    public async Task<Result<AdminUserListItemDto>> UpdateRoleAsync(
        ClaimsPrincipal principal, Guid targetId, FirebaseAdminRoleUpdateDto input, byte[] expectedVersion,
        string operationId, CancellationToken ct)
    {
        var role = input.Role?.Trim();
        var reason = input.Reason?.Trim();
        if (role is not (AppRoles.User or AppRoles.Writer or AppRoles.Admin) || reason?.Length > 512)
            return Reject<AdminUserListItemDto>(FirebaseAdminUserErrorKind.Validation, "invalid_role_change");

        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { targetId, role, reason, expectedVersion }));
        var accepted = await AcceptAsync(principal, targetId, UserAuditActions.RoleChange, operationId, hash,
            async (user, state, audit) =>
            {
                if (!user.RowVersion.AsSpan().SequenceEqual(expectedVersion))
                    return Reject<bool>(FirebaseAdminUserErrorKind.PreconditionFailed, "etag_mismatch");

                audit.DesiredVersion = state?.DesiredVersion;
                audit.BeforeState = user.Role;
                audit.AfterState = role;
                audit.Detail = reason;

                if (user.Role == role)
                    return Result.FromValue(false);
                if (user.Role == AppRoles.Admin && audit.ActorUserId == targetId)
                    return Reject<bool>(FirebaseAdminUserErrorKind.Forbidden, "self_demotion");
                if (user.Status != UserStatuses.Active || !await HasBindingAsync(principal, targetId, ct))
                    return Reject<bool>(FirebaseAdminUserErrorKind.Conflict, "role_change_unavailable");

                if (await IsLastActiveAdminAsync(user, ct))
                    return Reject<bool>(FirebaseAdminUserErrorKind.Conflict, "last_active_admin");
                if (state?.DesiredVersion == MaxClaimsVersion)
                    return Reject<bool>(FirebaseAdminUserErrorKind.Conflict, "claims_version_exhausted");

                var now = clock.GetUtcNow();
                var demotion = user.Role == AppRoles.Admin || user.Role == AppRoles.Writer && role == AppRoles.User;
                if (demotion)
                {
                    // Firebase の失効時刻と auth_time は秒単位。既存の失効基準は後退させない。
                    var cutoff = DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds()).UtcDateTime;
                    if (user.SessionValidAfter is null || user.SessionValidAfter < cutoff)
                        user.SessionValidAfter = cutoff;
                }

                user.Role = role;
                user.UpdatedAt = now.UtcDateTime;
                if (state is null)
                {
                    state = new ClaimsSyncState { UserId = targetId };
                    db.ClaimsSyncStates.Add(state);
                }

                state.DesiredVersion++;
                audit.DesiredVersion = state.DesiredVersion;
                state.Status = ClaimsSyncStatuses.Pending;
                state.LastErrorCode = null;
                QueueSync(state, now.UtcDateTime);
                if (demotion)
                    state.PendingActions |= ClaimsSyncActions.Revoke;
                return Result.FromValue(true);
            }, ct);

        return await FinishUserChangeAsync(targetId, accepted, ct);
    }

    /// <summary>ロールを変更せず、本人用招待の発行可否だけを更新する。</summary>
    public async Task<Result<AdminUserListItemDto>> UpdateInvitationPermissionAsync(
        ClaimsPrincipal principal, Guid targetId, bool canInvite, byte[] expectedVersion, string operationId, CancellationToken ct)
    {
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { targetId, canInvite, expectedVersion }));
        var accepted = await AcceptAsync(principal, targetId, UserAuditActions.InvitationPermission, operationId, hash,
            (user, _, audit) =>
            {
                if (!user.RowVersion.AsSpan().SequenceEqual(expectedVersion))
                    return Task.FromResult(Reject<bool>(FirebaseAdminUserErrorKind.PreconditionFailed, "etag_mismatch"));
                if (user.Role == AppRoles.Admin || (canInvite && user.Status != UserStatuses.Active))
                    return Task.FromResult(Reject<bool>(FirebaseAdminUserErrorKind.Conflict, "invitation_permission_unavailable"));

                audit.BeforeState = user.CanInvite.ToString();
                audit.AfterState = canInvite.ToString();
                user.CanInvite = canInvite;
                user.UpdatedAt = clock.GetUtcNow().UtcDateTime;
                // 発行時に DB を再確認するため、Claims の同期は不要。
                return Task.FromResult(Result.FromValue(false));
            }, ct);
        return await FinishUserChangeAsync(targetId, accepted, ct);
    }

    /// <summary>利用を停止するか、停止時の同期が完了したユーザーの再開を受け付ける。</summary>
    public Task<Result<AdminUserListItemDto>> UpdateStatusAsync(
        ClaimsPrincipal principal, Guid targetId, FirebaseAdminStatusUpdateDto input, byte[] expectedVersion,
        string operationId, CancellationToken ct)
    {
        if (input.Status is not (UserStatuses.Suspended or UserStatuses.Active))
            return Task.FromResult(Reject<AdminUserListItemDto>(FirebaseAdminUserErrorKind.Validation, "invalid_status_change"));

        return ChangeStatusAsync(principal, targetId, input.Status, input.Reason, expectedVersion, operationId, ct);
    }

    /// <summary>内部 ID と関連データを保持してユーザーの利用を終了する。</summary>
    public Task<Result<AdminUserListItemDto>> DeleteAsync(
        ClaimsPrincipal principal, Guid targetId, string? reason, byte[] expectedVersion, string operationId, CancellationToken ct)
        => ChangeStatusAsync(principal, targetId, UserStatuses.Deleted, reason, expectedVersion, operationId, ct);

    private async Task<Result<AdminUserListItemDto>> ChangeStatusAsync(
        ClaimsPrincipal principal, Guid targetId, string status, string? reason, byte[] expectedVersion,
        string operationId, CancellationToken ct)
    {
        reason = reason?.Trim();
        if (reason?.Length > 512)
            return Reject<AdminUserListItemDto>(FirebaseAdminUserErrorKind.Validation, "invalid_status_change");

        var action = status == UserStatuses.Deleted ? UserAuditActions.Delete : UserAuditActions.StatusChange;
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { targetId, status, reason, expectedVersion }));
        var accepted = await AcceptAsync(principal, targetId, action, operationId, hash,
            async (user, state, audit) =>
            {
                if (!user.RowVersion.AsSpan().SequenceEqual(expectedVersion))
                    return Reject<bool>(FirebaseAdminUserErrorKind.PreconditionFailed, "etag_mismatch");

                audit.BeforeState = user.Status;
                audit.AfterState = status;
                audit.Detail = reason;
                audit.DesiredVersion = state?.DesiredVersion;
                if (status == user.Status)
                    return Result.FromValue(false);

                if (status == UserStatuses.Active &&
                    user.Status == UserStatuses.PendingActivation && state is not null &&
                    await ClaimsSyncExecutionRepository.ResumeReceipts(db, targetId)
                        .AnyAsync(receipt => receipt.DesiredVersion == state.DesiredVersion, ct))
                {
                    audit.AfterState = user.Status;
                    return Result.FromValue(false);
                }

                if (user.Status == UserStatuses.Deleted ||
                    status == UserStatuses.Suspended && user.Status is not (UserStatuses.Active or UserStatuses.PendingActivation) ||
                    status == UserStatuses.Active && user.Status != UserStatuses.Suspended)
                    return Reject<bool>(FirebaseAdminUserErrorKind.Conflict, "invalid_status_transition");
                if (audit.ActorUserId == targetId)
                    return Reject<bool>(FirebaseAdminUserErrorKind.Forbidden,
                        status == UserStatuses.Deleted ? "self_deletion" : "self_suspension");
                if (await IsLastActiveAdminAsync(user, ct))
                    return Reject<bool>(FirebaseAdminUserErrorKind.Conflict, "last_active_admin");

                var resume = status == UserStatuses.Active;
                if (resume)
                {
                    if (user.SessionValidAfter is null || !await HasBindingAsync(principal, targetId, ct))
                        return Reject<bool>(FirebaseAdminUserErrorKind.Conflict, "resume_binding_required");
                    if (!AdminClaimsSyncStateDto.From(state).IsSynced)
                        return Reject<bool>(FirebaseAdminUserErrorKind.Conflict, "suspension_sync_pending");
                }

                if (state?.DesiredVersion == MaxClaimsVersion)
                    return Reject<bool>(FirebaseAdminUserErrorKind.Conflict, "claims_version_exhausted");

                var now = clock.GetUtcNow();
                user.UpdatedAt = now.UtcDateTime;
                user.Status = resume ? UserStatuses.PendingActivation : status;
                if (!resume)
                {
                    // auth_time は秒単位なので、操作と同じ秒に開始したセッションも失効対象にする。
                    var cutoff = DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds() + 1).UtcDateTime;
                    if (user.SessionValidAfter is null || user.SessionValidAfter < cutoff)
                        user.SessionValidAfter = cutoff;
                }

                if (state is null)
                {
                    if (!await db.UserIdentities.AnyAsync(i => i.UserId == targetId && i.IdentityProvider == "Firebase", ct))
                        return Result.FromValue(false);

                    state = new ClaimsSyncState { UserId = targetId };
                    db.ClaimsSyncStates.Add(state);
                }

                state.DesiredVersion++;
                audit.DesiredVersion = state.DesiredVersion;
                state.Status = ClaimsSyncStatuses.Pending;
                state.LastErrorCode = null;
                state.PendingActions = ClaimsSyncActions.Revoke | (resume ? ClaimsSyncActions.Enable : ClaimsSyncActions.Disable);
                QueueSync(state, now.UtcDateTime);
                return Result.FromValue(true);
            }, ct);

        return await FinishUserChangeAsync(targetId, accepted, ct);
    }

    private async Task<Result<AdminUserListItemDto>> FinishUserChangeAsync(Guid targetId, Result<bool> accepted, CancellationToken ct)
    {
        if (!accepted.IsSuccessful)
            return accepted.Error is DbUpdateConcurrencyException
                ? Reject<AdminUserListItemDto>(FirebaseAdminUserErrorKind.PreconditionFailed, "etag_mismatch")
                : Result.FromException<AdminUserListItemDto>(accepted.Error!);
        if (accepted.Value)
            await TrySyncAsync(targetId, force: false, ct);

        return await ReadAsync(async () =>
        {
            var row = await UsersWithSync().SingleOrDefaultAsync(item => item.User.UserId == targetId, ct);
            return row is null ? UserNotFound<AdminUserListItemDto>() : Result.FromValue(ToListItem(row));
        }, ct);
    }

    /// <summary>同期予定の状態を取得し、閲覧を監査する。</summary>
    public Task<Result<AdminClaimsSyncStateDto>> GetSyncStateAsync(ClaimsPrincipal principal, Guid targetId, CancellationToken ct)
        => ReadAsync(async () =>
        {
            var row = await UsersWithSync().SingleOrDefaultAsync(item => item.User.UserId == targetId, ct);
            if (row is null)
                return UserNotFound<AdminClaimsSyncStateDto>();

            db.UserAuditLogs.Add(Audit(VerifiedActorId(principal), targetId, UserAuditActions.ClaimsSyncRead));
            await db.SaveChangesAsync(ct);
            return Result.FromValue(AdminClaimsSyncStateDto.From(row.Sync));
        }, ct);

    /// <summary>最新 DB への再同期を永続化し、同じ受付の再送では状態だけを返す。</summary>
    public async Task<Result<AdminClaimsSyncStateDto>> ResyncAsync(
        ClaimsPrincipal principal, Guid targetId, string operationId, CancellationToken ct)
    {
        var hash = SHA256.HashData(targetId.ToByteArray());
        var accepted = await AcceptAsync(principal, targetId, UserAuditActions.ClaimsResync, operationId, hash,
            async (_, state, audit) =>
            {
                if (state is null || !await HasBindingAsync(principal, targetId, ct))
                    return Reject<bool>(FirebaseAdminUserErrorKind.Conflict, "claims_sync_not_configured");

                audit.DesiredVersion = state.DesiredVersion;
                QueueSync(state, clock.GetUtcNow().UtcDateTime);
                return Result.FromValue(true);
            }, ct);

        if (!accepted.IsSuccessful)
            return accepted.Error is DbUpdateConcurrencyException
                ? Reject<AdminClaimsSyncStateDto>(FirebaseAdminUserErrorKind.Conflict, "claims_sync_conflict")
                : Result.FromException<AdminClaimsSyncStateDto>(accepted.Error!);
        if (accepted.Value)
            await TrySyncAsync(targetId, force: true, ct);

        return await ReadAsync(async () =>
        {
            var row = await UsersWithSync().SingleOrDefaultAsync(item => item.User.UserId == targetId, ct);
            return row is null ? UserNotFound<AdminClaimsSyncStateDto>() : Result.FromValue(AdminClaimsSyncStateDto.From(row.Sync));
        }, ct);
    }

    private Task<Result<bool>> AcceptAsync(ClaimsPrincipal principal, Guid targetId, string action, string operationId,
        byte[] hash, Func<User, ClaimsSyncState?, UserAuditLog, Task<Result<bool>>> stage, CancellationToken ct)
        => unitOfWork.ExecuteAsVerifiedFirebaseAdminAsync(principal, async actorId =>
        {
            var receipt = await db.UserAuditLogs.AsNoTracking().SingleOrDefaultAsync(log =>
                log.ActorUserId == actorId && log.Action == action && log.OperationId == operationId && log.IsOperationReceipt, ct);
            if (receipt is not null)
                return receipt.RequestHash!.AsSpan().SequenceEqual(hash)
                    ? Result.FromValue(false)
                    : Reject<bool>(FirebaseAdminUserErrorKind.Conflict, "idempotency_key_reused");

            var user = await db.Users.SingleOrDefaultAsync(u => u.UserId == targetId, ct);
            if (user is null)
                return UserNotFound<bool>();

            var state = await db.ClaimsSyncStates.SingleOrDefaultAsync(s => s.UserId == targetId, ct);
            var audit = Audit(actorId, targetId, action);
            audit.OperationId = operationId;
            var result = await stage(user, state, audit);
            if (result.IsSuccessful)
                unitOfWork.AddOperationReceipt(audit, hash);
            return result;
        }, ct);

    private async Task<bool> IsLastActiveAdminAsync(User user, CancellationToken ct)
        => user.Role == AppRoles.Admin && user.Status == UserStatuses.Active && !await db.Users.AnyAsync(u =>
            u.UserId != user.UserId && u.Role == AppRoles.Admin && u.Status == UserStatuses.Active, ct);

    private async Task<bool> HasBindingAsync(ClaimsPrincipal principal, Guid targetId, CancellationToken ct)
    {
        var binding = await db.UserIdentities.Where(i =>
                i.UserId == targetId && i.IdentityProvider == "Firebase" && i.RevokedAt == null)
            .Select(i => new { i.Issuer, i.ExternalUserId }).SingleOrDefaultAsync(ct);
        return binding is not null && binding.Issuer == principal.FindFirstValue("iss") &&
            !string.IsNullOrWhiteSpace(binding.ExternalUserId);
    }

    private async Task TrySyncAsync(Guid targetId, bool force, CancellationToken ct)
    {
        var outcome = await claimsSync.SyncAsync(targetId, force, ct);
        if (!outcome.IsSuccessful)
            logger.LogWarning("管理操作の確定後に Claims 同期を完了できませんでした。");
    }

    private async Task<Result<T>> ReadAsync<T>(Func<Task<Result<T>>> read, CancellationToken ct)
    {
        try
        {
            return await read();
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException)
        {
            ct.ThrowIfCancellationRequested();
            logger.LogWarning("管理ユーザー情報の DB 読み取りまたは閲覧監査に失敗しました。");
            return Reject<T>(FirebaseAdminUserErrorKind.Unavailable, "database_unavailable");
        }
    }

    private IQueryable<UserWithSync> UsersWithSync() =>
        from user in db.Users.AsNoTracking()
        join sync in db.ClaimsSyncStates.AsNoTracking() on user.UserId equals sync.UserId into states
        from sync in states.DefaultIfEmpty()
        select new UserWithSync { User = user, Sync = sync };

    private AdminUserListItemDto ToListItem(UserWithSync row)
    {
        var dto = mapper.ToListItem(row.User);
        dto.ETag = FormatETag(row.User.RowVersion);
        dto.ClaimsSync = AdminClaimsSyncStateDto.From(row.Sync);
        return dto;
    }

    internal static string FormatETag(byte[] rowVersion) => UserMapper.FormatETag(rowVersion);

    internal static void QueueSync(ClaimsSyncState state, DateTime now)
    {
        if (state.Status == ClaimsSyncStatuses.Synced)
            state.Status = ClaimsSyncStatuses.Pending;
        state.PendingActions |= ClaimsSyncActions.Claims;
        state.NextAttemptAt = null;
        state.AttemptCount = 0;
        state.UpdatedAt = now;
    }

    private static Guid VerifiedActorId(ClaimsPrincipal principal) => Guid.Parse(principal.FindFirstValue("app_user_id")!);

    private static UserAuditLog Audit(Guid actorId, Guid targetId, string action) => new()
    {
        ActorUserId = actorId, TargetUserId = targetId, Action = action, Result = UserAuditResults.Success,
        ActorIdKind = UserAuditIdKinds.InternalUserId, TargetIdKind = UserAuditIdKinds.InternalUserId
    };

    private static Result<T> UserNotFound<T>() => Reject<T>(FirebaseAdminUserErrorKind.NotFound, "user_not_found");

    private static Result<T> Reject<T>(FirebaseAdminUserErrorKind kind, string code)
        => Result.FromException<T>(new FirebaseAdminUserError(kind, code));

    private sealed class UserWithSync
    {
        internal required User User { get; init; }
        internal ClaimsSyncState? Sync { get; init; }
    }
}
