using System.Security.Cryptography;
using System.Text.Json;
using DotNext;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Application.Errors;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

internal enum IdentityMaintenanceMode { Bootstrap, Migrate, Recover }

internal sealed record IdentityMaintenanceRequest(string ProjectId, string Uid, string Provider, string ProviderSubject,
    Guid UserId, Guid OperatorId, Guid OperationId, string VerificationMethod, Guid EvidenceId, string Reason,
    bool CreateUser = false, string? UserName = null, Guid? LegacyOid = null, string? OldUid = null);

/// <summary>保守プロセスからだけ呼び出す、確認済み Firebase UID の紐付け。</summary>
internal sealed class IdentityMaintenanceService(UserDataSession db, IClaimsSyncPersistence persistence,
    IFirebaseUserAdmin firebase, IClaimsSyncService claimsSync, TimeProvider clock, string projectId)
{
    private const string BootstrapAction = "MaintenanceBootstrap";
    private const string MigrateAction = "MaintenanceMigrate";
    private const string RecoverAction = "MaintenanceRecover";
    private const string RetireAction = "MaintenanceRetireUid";
    private readonly UserManagementUnitOfWork unit = new(db);
    private readonly string issuer = $"https://securetoken.google.com/{projectId}";

    internal IdentityMaintenanceService(UserDbContext db, DbContextOptions<UserDbContext> options,
        IFirebaseUserAdmin firebase, IClaimsSyncService claimsSync, TimeProvider clock, string projectId)
        : this(db, new ClaimsSyncExecutionRepository(options), firebase, claimsSync, clock, projectId)
    {
    }

    internal static bool IsValid(IdentityMaintenanceMode mode, IdentityMaintenanceRequest input, string projectId) =>
        input.ProjectId == projectId && IsText(input.Uid, 128) && IsText(input.ProviderSubject, 256)
        && input.Provider is "google.com" or "microsoft.com"
        && input.UserId != Guid.Empty && input.OperatorId != Guid.Empty && input.OperationId != Guid.Empty
        && input.EvidenceId != Guid.Empty && input.VerificationMethod is "InPerson" or "KnownPhone" or "KnownMessaging"
        && (mode switch
        {
            IdentityMaintenanceMode.Bootstrap => input.Reason == "FirstAdmin" && input.OldUid is null &&
                (input.CreateUser ? IsText(input.UserName, 100) && input.LegacyOid is null : HasLegacyTarget(input)),
            IdentityMaintenanceMode.Migrate => input.Reason == "LegacyCutover" && input.OldUid is null
                && !input.CreateUser && HasLegacyTarget(input),
            IdentityMaintenanceMode.Recover => input.Reason is "LostAccess" or "ProviderChange" or "Compromised" or "DeletedUid"
                && IsText(input.OldUid, 128) && input.OldUid != input.Uid && !input.CreateUser
                && input.UserName is null && input.LegacyOid is null,
            _ => false
        });

    internal async Task<Result<ClaimsSyncOutcome>> ExecuteAsync(IdentityMaintenanceMode mode,
        IdentityMaintenanceRequest input, string idToken, CancellationToken ct)
    {
        if (!IsValid(mode, input, projectId))
            return Reject<ClaimsSyncOutcome>("invalid_maintenance_request");

        var action = mode switch
        {
            IdentityMaintenanceMode.Bootstrap => BootstrapAction,
            IdentityMaintenanceMode.Migrate => MigrateAction,
            _ => RecoverAction
        };
        var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { action, input }));

        // 確定済みの再送は、新しい紐付けや外部での旧 UID 停止を開始しない。
        var replay = await unit.ExecuteAdminChangeAsync(() => CheckReceiptAsync(input, action, hash, ct), ct);
        if (!replay.IsSuccessful)
            return Result.FromException<ClaimsSyncOutcome>(replay.Error!);
        if (replay.Value)
            return await claimsSync.SyncAsync(input.UserId, force: true, ct: ct);

        var candidate = await VerifyCandidateAsync(input, idToken, ct);
        if (!candidate.IsSuccessful)
            return Result.FromException<ClaimsSyncOutcome>(candidate.Error!);

        var committed = mode == IdentityMaintenanceMode.Recover
            ? await RecoverAsync(input, hash, idToken, ct)
            : await unit.ExecuteAdminChangeAsync(async () =>
            {
                var receipt = await CheckReceiptAsync(input, action, hash, ct);
                return !receipt.IsSuccessful || receipt.Value
                    ? receipt
                    : await BindFirstAsync(mode, input, candidate.Value, action, hash, ct);
            }, ct);

        return committed.IsSuccessful
            ? await claimsSync.SyncAsync(input.UserId, force: true, ct: ct)
            : Result.FromException<ClaimsSyncOutcome>(committed.Error!);
    }

    private async Task<Result<FirebaseVerifiedIdentity>> VerifyCandidateAsync(IdentityMaintenanceRequest input,
        string idToken, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var verified = await firebase.VerifyIdTokenAsync(idToken, budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            var now = clock.GetUtcNow();
            if (!verified.IsSuccessful)
                return Reject<FirebaseVerifiedIdentity>((verified.Error as FirebaseAdminOperationException)?.Failure is
                    FirebaseAdminFailure.Unavailable or FirebaseAdminFailure.PermissionDenied
                    ? "firebase_verification_unavailable" : "candidate_not_verified");
            var candidate = verified.Value;
            return candidate.Uid == input.Uid && candidate.EmailVerified && IsText(candidate.Email, 256) &&
                candidate.AuthenticatedAt <= now && candidate.AuthenticatedAt >= now.AddMinutes(-5) &&
                candidate.Providers.Any(p => p.Provider == input.Provider && p.Subject == input.ProviderSubject)
                    ? verified : Reject<FirebaseVerifiedIdentity>("candidate_not_verified");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Reject<FirebaseVerifiedIdentity>("firebase_verification_unavailable");
        }
    }

    private async Task<Result<bool>> BindFirstAsync(IdentityMaintenanceMode mode, IdentityMaintenanceRequest input,
        FirebaseVerifiedIdentity candidate, string action, byte[] hash, CancellationToken ct)
    {
        if (mode == IdentityMaintenanceMode.Bootstrap && await db.Users.AnyAsync(user => user.Role == AppRoles.Admin &&
            (user.Status == UserStatuses.Active || user.Status == UserStatuses.PendingActivation), ct))
            return Reject<bool>("active_admin_exists");
        if (await UidUsedAsync(input.Uid, ct) || await db.UserIdentities.AnyAsync(i => i.UserId == input.UserId, ct))
            return Reject<bool>("identity_already_used");

        var now = clock.GetUtcNow().UtcDateTime;
        var user = await db.UserAsync(input.UserId, ct);
        if (input.CreateUser)
        {
            if (user is not null || await new UserRepository(db).GetByNormalizedEmailAsync(candidate.Email!) is not null)
                return Reject<bool>("new_user_unavailable");
            user = new User { UserId = input.UserId, Email = candidate.Email!, UserName = input.UserName!, CreatedAt = now };
            db.Users.Add(user);
        }
        else if (user is null || user.EntraObjectId != input.LegacyOid ||
            user.Status is not (UserStatuses.Active or UserStatuses.Pending) ||
            (mode == IdentityMaintenanceMode.Migrate &&
                (user.Role is not (AppRoles.User or AppRoles.Writer or AppRoles.Admin) ||
                 user.Role == AppRoles.Admin && user.Status != UserStatuses.Active)))
        {
            return Reject<bool>("legacy_target_unavailable");
        }

        var state = await db.ClaimsAsync(input.UserId, ct);
        if (state?.DesiredVersion == FirebaseAdminUserService.MaxClaimsVersion)
            return Reject<bool>("claims_version_exhausted");
        state ??= AddSyncState(input.UserId);
        state.DesiredVersion++;

        var beforeStatus = input.CreateUser ? null : user.Status;
        if (mode == IdentityMaintenanceMode.Bootstrap)
            user.Role = AppRoles.Admin;
        user.Status = UserStatuses.Active;
        CompleteBinding(input, user, state, action, hash, beforeStatus, now);
        return Result.FromValue(true);
    }

    private async Task<Result<bool>> RecoverAsync(IdentityMaintenanceRequest input, byte[] hash, string idToken, CancellationToken ct)
    {
        // 同期が旧 UID へ書き込む処理を先に終わらせ、停止から新 UID 確定まで同じ排他を保持する。
        await using var session = persistence.CreateSession();
        await session.OpenAsync(ct);
        if (!await session.TryLockAsync(issuer, input.OldUid!, ct))
            return Reject<bool>("old_uid_busy");

        var stage = await unit.ExecuteAdminChangeAsync(() => StageRetirementAsync(input, hash, ct), ct);
        if (!stage.IsSuccessful)
            return Result.FromException<bool>(stage.Error!);
        if (stage.Value is not { } cutoff)
            return Result.FromValue(true);

        if (!await RetireFirebaseUserAsync(session, input.OldUid!, cutoff, ct))
            return Reject<bool>("old_uid_retirement_pending");

        var candidate = await VerifyCandidateAsync(input, idToken, ct);
        if (!candidate.IsSuccessful)
            return Result.FromException<bool>(candidate.Error!);

        return await unit.ExecuteAdminChangeAsync(async () =>
        {
            var receipt = await FindReceiptAsync(input, RetireAction, ct);
            var user = await db.UserAsync(input.UserId, ct);
            var state = await db.ClaimsAsync(input.UserId, ct);
            if (user is null || state is null || !MatchesRequest(receipt, hash) || state.DesiredVersion != receipt!.DesiredVersion ||
                user.Status != UserStatuses.Active || user.SessionValidAfter != cutoff.UtcDateTime ||
                await CosmosIdentityRepository.FindForUserAsync(db, input.UserId, ct) is not null || await UidUsedAsync(input.Uid, ct))
                return Reject<bool>("recovery_target_changed");

            CompleteBinding(input, user, state, RecoverAction, hash, user.Status, clock.GetUtcNow().UtcDateTime);
            return Result.FromValue(true);
        }, ct);
    }

    private async Task<Result<DateTimeOffset?>> StageRetirementAsync(IdentityMaintenanceRequest input, byte[] hash, CancellationToken ct)
    {
        var completed = await CheckReceiptAsync(input, RecoverAction, hash, ct);
        if (!completed.IsSuccessful)
            return Result.FromException<DateTimeOffset?>(completed.Error!);
        if (completed.Value)
            return Result.FromValue<DateTimeOffset?>(null);

        var stage = await FindReceiptAsync(input, RetireAction, ct);
        var user = await db.UserAsync(input.UserId, ct);
        var state = await db.ClaimsAsync(input.UserId, ct);
        var old = await CosmosIdentityRepository.FindByUidAsync(db, issuer, input.OldUid!, ct, active: false, track: true);
        if (user is null || user.Status != UserStatuses.Active || user.Role is not (AppRoles.User or AppRoles.Writer or AppRoles.Admin)
            || old is null || old.UserId != input.UserId || old.ExternalUserId != input.OldUid || state is null || await UidUsedAsync(input.Uid, ct))
            return Reject<DateTimeOffset?>("recovery_target_unavailable");

        if (stage is not null)
            return MatchesRequest(stage, hash) && old.RevokedAt is not null && state.DesiredVersion == stage.DesiredVersion &&
                user.SessionValidAfter is { } existing && await CosmosIdentityRepository.FindForUserAsync(db, input.UserId, ct) is null
                ? Result.FromValue<DateTimeOffset?>(new DateTimeOffset(existing, TimeSpan.Zero))
                : Reject<DateTimeOffset?>("recovery_target_changed");

        if (old.RevokedAt is not null || state.DesiredVersion == FirebaseAdminUserService.MaxClaimsVersion)
            return Reject<DateTimeOffset?>("recovery_target_unavailable");

        var now = clock.GetUtcNow();
        var cutoff = DateTimeOffset.FromUnixTimeSeconds(now.ToUnixTimeSeconds() + 1);
        if (user.SessionValidAfter > cutoff.UtcDateTime)
            cutoff = new DateTimeOffset(user.SessionValidAfter.Value, TimeSpan.Zero);
        old.RevokedAt = now.UtcDateTime;
        user.SessionValidAfter = cutoff.UtcDateTime;
        user.UpdatedAt = now.UtcDateTime;
        state.DesiredVersion++;
        QueueSync(state, now.UtcDateTime, ClaimsSyncActions.Disable | ClaimsSyncActions.Revoke);
        AddReceipt(input, RetireAction, hash, user.Status, state, now.UtcDateTime);
        return Result.FromValue<DateTimeOffset?>(cutoff);
    }

    private async Task<bool> RetireFirebaseUserAsync(IClaimsSyncSession session, string uid, DateTimeOffset cutoff, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var observed = await firebase.GetUserAsync(uid, budget.Token);
            if (!observed.IsSuccessful || observed.Value.Uid != uid)
                return IsMissing(observed.Error);
            if (!observed.Value.Disabled && !await WriteAsync(() => firebase.SetDisabledAsync(uid, true, budget.Token)))
                return false;
            if (observed.Value.CustomClaims.Count != 0 &&
                !await WriteAsync(() => firebase.SetCustomClaimsAsync(uid, new Dictionary<string, object>(), budget.Token)))
                return false;
            if (observed.Value.TokensValidAfter < cutoff)
            {
                for (var delay = cutoff - clock.GetUtcNow(); delay > TimeSpan.Zero; delay = cutoff - clock.GetUtcNow())
                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Ceiling(delay.TotalMilliseconds)), budget.Token);
                if (!await WriteAsync(() => firebase.RevokeRefreshTokensAsync(uid, budget.Token)))
                    return false;
            }
            var after = await firebase.GetUserAsync(uid, budget.Token);
            return IsMissing(after.Error) || after.IsSuccessful && after.Value.Uid == uid && after.Value.Disabled &&
                after.Value.CustomClaims.Count == 0 && after.Value.TokensValidAfter >= cutoff;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }

        async Task<bool> WriteAsync(Func<Task<Result<bool>>> write)
        {
            await session.BeginFirebaseWriteAsync(null, ct);
            var result = await write();
            if (result.IsSuccessful || result.Error is FirebaseAdminOperationException
                { Failure: not FirebaseAdminFailure.Unavailable })
                await session.EndFirebaseWriteAsync(ct);
            return Succeeded(result);
        }
    }

    private async Task<Result<bool>> CheckReceiptAsync(IdentityMaintenanceRequest input, string action, byte[] hash, CancellationToken ct)
    {
        var operationId = input.OperationId.ToString("D");
        var receipts = await db.QueryAsync((UserAuditLog a) => a.OperationId == operationId &&
            a.ActorIdKind == UserAuditIdKinds.MaintenanceOperator && a.IsOperationReceipt, ct);
        if (receipts.Any(a => !MatchesRequest(a, hash)))
            return Reject<bool>("maintenance_operation_id_reused");
        if (!receipts.Any(a => a.Action == action))
            return Result.FromValue(false);

        var binding = await CosmosIdentityRepository.FindForUserAsync(db, input.UserId, ct);
        return binding?.Issuer == issuer && binding.ExternalUserId == input.Uid
            ? Result.FromValue(true) : Reject<bool>("maintenance_binding_superseded");
    }

    private Task<UserAuditLog?> FindReceiptAsync(IdentityMaintenanceRequest input, string action, CancellationToken ct)
    {
        var operationId = input.OperationId.ToString("D");
        return db.FindUniqueAsync($"receipt:{UserAuditIdKinds.MaintenanceOperator}", [action, operationId],
            (UserAuditLog a) => a.OperationId == operationId && a.ActorIdKind == UserAuditIdKinds.MaintenanceOperator &&
                a.Action == action && a.IsOperationReceipt, ct);
    }

    private void CompleteBinding(IdentityMaintenanceRequest input, User user, ClaimsSyncState state,
        string action, byte[] hash, string? beforeStatus, DateTime now)
    {
        db.UserIdentities.Add(new UserIdentity { UserId = input.UserId, Issuer = issuer, ExternalUserId = input.Uid, CreatedAt = now });
        user.UpdatedAt = now;
        QueueSync(state, now, ClaimsSyncActions.Claims);
        AddReceipt(input, action, hash, beforeStatus, state, now);
    }

    private void AddReceipt(IdentityMaintenanceRequest input, string action, byte[] hash,
        string? beforeStatus, ClaimsSyncState state, DateTime now) =>
        unit.AddMaintenanceReceipt(new UserAuditLog
        {
            ActorUserId = input.OperatorId, ActorIdKind = UserAuditIdKinds.MaintenanceOperator,
            TargetUserId = input.UserId, TargetIdKind = UserAuditIdKinds.InternalUserId,
            Action = action, Result = UserAuditResults.Success, OperationId = input.OperationId.ToString("D"),
            VerificationMethod = input.VerificationMethod, DesiredVersion = state.DesiredVersion, CreatedAt = now,
            BeforeState = beforeStatus, AfterState = action == RetireAction ? "BindingRevoked" : UserStatuses.Active,
            Detail = JsonSerializer.Serialize(new { input.ProjectId, input.Provider, input.Reason, input.EvidenceId })
        }, hash);

    private async Task<bool> UidUsedAsync(string uid, CancellationToken ct) =>
        await CosmosIdentityRepository.FindByUidAsync(db, issuer, uid, ct, active: false) is not null;

    private ClaimsSyncState AddSyncState(Guid userId)
    {
        var state = new ClaimsSyncState { UserId = userId };
        db.ClaimsSyncStates.Add(state);
        return state;
    }

    private static void QueueSync(ClaimsSyncState state, DateTime now, ClaimsSyncActions actions)
    {
        state.Status = ClaimsSyncStatuses.Pending;
        state.SyncedVersion = null;
        state.LastErrorCode = null;
        state.PendingActions = actions;
        FirebaseAdminUserService.QueueSync(state, now);
    }

    private static bool MatchesRequest(UserAuditLog? receipt, byte[] hash) =>
        receipt?.RequestHash is { } saved && CryptographicOperations.FixedTimeEquals(saved, hash);

    private static bool HasLegacyTarget(IdentityMaintenanceRequest input) =>
        input.UserName is null && input.LegacyOid is { } oid && oid != Guid.Empty;

    private static bool IsText(string? value, int max) =>
        value is { Length: > 0 } && value.Length <= max && value == value.Trim() && !value.Any(char.IsControl);

    private static bool IsMissing(Exception? error) =>
        error is FirebaseAdminOperationException { Failure: FirebaseAdminFailure.UserNotFound };

    private static bool Succeeded(Result<bool> result) => result.IsSuccessful && result.Value;

    private static Result<T> Reject<T>(string code) =>
        Result.FromException<T>(new FirebaseAdminUserError(FirebaseAdminUserErrorKind.Conflict, code));
}
