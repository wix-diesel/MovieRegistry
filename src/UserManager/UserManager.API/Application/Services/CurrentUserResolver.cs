using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq.Expressions;
using System.Security.Claims;
using DotNext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MovieCollector.Shared.Authorization;
using UserManager.API.Application.Errors;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Application.Services;

/// <summary>検証済みの FirebaseHuman ID トークンを毎回最新のユーザー状態と照合する。</summary>
public sealed class CurrentUserResolver(
    UserDbContext db, ILogger<CurrentUserResolver> logger, IFirebaseUserAdmin? firebase = null)
{
    /// <summary>FirebaseHuman で認証された主体と同じ Bearer トークンを照合し、内部ユーザー ID を返す。</summary>
    public async Task<Result<Guid>> ResolveAsync(ClaimsPrincipal principal, string? idToken,
        FirebaseHumanCurrentRequirement requirement, CancellationToken ct = default)
    {
        var result = await ResolveActorAsync(principal, idToken, requirement, ct);
        return result.IsSuccessful ? Result.FromValue(result.Value.UserId) : Result.FromException<Guid>(result.Error!);
    }

    internal async Task<Result<FirebaseActor>> ResolveActorAsync(ClaimsPrincipal principal, string? idToken,
        FirebaseHumanCurrentRequirement requirement, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idToken) || idToken.Length > AuthorizationCheckContract.MaximumBodyBytes)
            return Reject(CurrentUserAuthorizationFailure.Unauthenticated);

        var database = await CheckDatabaseAsync(principal, requirement, ct);
        if (!database.IsSuccessful)
            return database;
        if (firebase is null)
            return Reject(CurrentUserAuthorizationFailure.Unavailable);

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var verified = await firebase.VerifyIdTokenAsync(idToken, budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            if (verified.IsSuccessful)
                return verified.Value.Uid == database.Value.Uid
                    ? database
                    : Reject(CurrentUserAuthorizationFailure.Unauthenticated);

            return Reject((verified.Error as FirebaseAdminOperationException)?.Failure switch
            {
                FirebaseAdminFailure.InvalidToken or FirebaseAdminFailure.TokenRevoked or
                    FirebaseAdminFailure.InvalidArgument => CurrentUserAuthorizationFailure.Unauthenticated,
                FirebaseAdminFailure.UserDisabled or FirebaseAdminFailure.UserNotFound =>
                    CurrentUserAuthorizationFailure.Forbidden,
                _ => CurrentUserAuthorizationFailure.Unavailable
            });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Reject(CurrentUserAuthorizationFailure.Unavailable);
        }
    }

    internal Task<Result<Guid>> RecheckAdminAsync(ClaimsPrincipal principal, CancellationToken ct) =>
        RecheckAsync(principal, AppRoles.Admin, ct);

    internal async Task<Result<Guid>> RecheckAsync(ClaimsPrincipal principal, string minimumRole, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            return Denied(CurrentUserAuthorizationFailure.Unavailable);

        var database = await CheckDatabaseAsync(principal, new FirebaseHumanCurrentRequirement(minimumRole), ct);
        return database.IsSuccessful ? Result.FromValue(database.Value.UserId) : Result.FromException<Guid>(database.Error!);
    }

    internal static Result<Guid> Denied(CurrentUserAuthorizationFailure failure) =>
        Result.FromException<Guid>(new CurrentUserAuthorizationException(failure));

    private async Task<Result<FirebaseActor>> CheckDatabaseAsync(ClaimsPrincipal principal,
        FirebaseHumanCurrentRequirement requirement, CancellationToken ct)
    {
        if (principal.Identities.ToArray() is not [var identity] || !identity.IsAuthenticated ||
            identity.AuthenticationType != FirebaseHumanDefaults.AuthenticationScheme)
            return Reject(CurrentUserAuthorizationFailure.Unauthenticated);

        var role = identity.FindFirst("role")?.Value;
        if (!requirement.AllowsRole(role) ||
            !Guid.TryParse(identity.FindFirst("app_user_id")?.Value, out var userId) || userId == Guid.Empty ||
            !TryReadNumber(identity, "claims_version", out var version) || version is < 1 or > AuthorizationCheckContract.MaximumVersion)
            return Reject(CurrentUserAuthorizationFailure.Forbidden);

        var uid = identity.FindFirst("sub")?.Value;
        var issuer = identity.FindFirst("iss")?.Value;
        if (string.IsNullOrEmpty(uid) || string.IsNullOrEmpty(issuer) ||
            !TryReadNumber(identity, "auth_time", out var authTime) || authTime is < 0 or > 253_402_300_799)
            return Reject(CurrentUserAuthorizationFailure.Unauthenticated);

        var read = await ReadCurrentAsync(issuer, binding => binding.ExternalUserId == uid, ct);
        if (!read.IsSuccessful)
            return Result.FromException<FirebaseActor>(read.Error!);
        var current = read.Value;

        // SQL の末尾空白を無視する文字列比較だけで外部 ID を承認しない。
        if (current is null || current.UserId != userId || current.ExternalUserId != uid ||
            current.Role != role || !current.IsCurrent(issuer, version))
            return Reject(CurrentUserAuthorizationFailure.Forbidden);

        if (current.SessionValidAfter is { } validAfter && DateTimeOffset.FromUnixTimeSeconds(authTime).UtcDateTime < validAfter)
            return Reject(CurrentUserAuthorizationFailure.Unauthenticated);

        return Result.FromValue(new FirebaseActor(userId, uid, current.DesiredVersion));
    }

    internal async Task<Result<FirebaseActor>> ResolveTaskActorAsync(Guid actorId, long version, string issuer,
        CancellationToken ct)
    {
        var read = await ReadCurrentAsync(issuer, binding => binding.UserId == actorId, ct);
        if (!read.IsSuccessful)
            return Result.FromException<FirebaseActor>(read.Error!);
        var current = read.Value;
        if (current is null || !new FirebaseHumanCurrentRequirement(AppRoles.Writer).AllowsRole(current.Role) ||
            !current.IsCurrent(issuer, version))
            return Reject(CurrentUserAuthorizationFailure.Forbidden);
        if (firebase is null)
            return Reject(CurrentUserAuthorizationFailure.Unavailable);

        var user = await firebase.GetUserAsync(current.ExternalUserId, ct);
        if (!user.IsSuccessful)
            return Reject((user.Error as FirebaseAdminOperationException)?.Failure == FirebaseAdminFailure.UserNotFound
                ? CurrentUserAuthorizationFailure.Forbidden : CurrentUserAuthorizationFailure.Unavailable);
        return !user.Value.Disabled && user.Value.Uid == current.ExternalUserId
            ? Result.FromValue(new FirebaseActor(actorId, current.ExternalUserId, current.DesiredVersion))
            : Reject(CurrentUserAuthorizationFailure.Forbidden);
    }

    private async Task<Result<CurrentState?>> ReadCurrentAsync(string issuer,
        Expression<Func<UserIdentity, bool>> match, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            // 毎回 DB から読み、追跡済みの値やプロフィールは取得しない。
            var current = await (
                from binding in db.UserIdentities.AsNoTracking().Where(match)
                where binding.IdentityProvider == "Firebase" && binding.Issuer == issuer && binding.RevokedAt == null
                join user in db.Users on binding.UserId equals user.UserId
                join sync in db.ClaimsSyncStates on user.UserId equals sync.UserId
                select new CurrentState(binding.IdentityProvider, binding.Issuer, binding.ExternalUserId, user.UserId,
                    user.Role, user.Status, user.SessionValidAfter, sync.DesiredVersion,
                    sync.SyncedVersion, sync.Status, sync.PendingActions)).SingleOrDefaultAsync(budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            return Result.FromValue(current);
        }
        catch (Exception ex) when (ex is DbException or TimeoutException or InvalidOperationException ||
                                   ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
            logger.LogWarning("最新ユーザー権限のDB照合に失敗しました。");
            return Result.FromException<CurrentState?>(new CurrentUserAuthorizationException(CurrentUserAuthorizationFailure.Unavailable));
        }
    }

    private static bool TryReadNumber(ClaimsIdentity identity, string claim, out long value) =>
        long.TryParse(identity.FindFirst(claim)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    private static Result<FirebaseActor> Reject(CurrentUserAuthorizationFailure failure) =>
        Result.FromException<FirebaseActor>(new CurrentUserAuthorizationException(failure));

    internal sealed record FirebaseActor(Guid UserId, string Uid, long Version);

    private sealed record CurrentState(string IdentityProvider, string Issuer, string ExternalUserId, Guid UserId,
        string Role, string Status, DateTime? SessionValidAfter, long DesiredVersion, long? SyncedVersion,
        string SyncStatus, ClaimsSyncActions PendingActions)
    {
        internal bool IsCurrent(string issuer, long version) =>
            IdentityProvider == "Firebase" && Issuer == issuer && Status == UserStatuses.Active &&
            DesiredVersion == version && SyncedVersion == version && SyncStatus == ClaimsSyncStatuses.Synced &&
            PendingActions == ClaimsSyncActions.None;
    }
}
