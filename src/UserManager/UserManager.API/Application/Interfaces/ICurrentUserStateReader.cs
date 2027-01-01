using DotNext;

namespace UserManager.API.Application.Interfaces;

internal interface ICurrentUserStateReader
{
    bool CanRecheckInCurrentTransaction { get; }
    Task<Result<CurrentUserState?>> ReadByUidAsync(string issuer, string uid, CancellationToken ct);
    Task<Result<CurrentUserState?>> ReadByUserIdAsync(string issuer, Guid userId, CancellationToken ct);
}

internal sealed record CurrentUserState(string IdentityProvider, string Issuer, string ExternalUserId, Guid UserId,
    string Role, string Status, DateTime? SessionValidAfter, long DesiredVersion, long? SyncedVersion,
    string SyncStatus, ClaimsSyncActions PendingActions)
{
    internal bool IsCurrent(string issuer, long version) =>
        IdentityProvider == "Firebase" && Issuer == issuer && Status == UserStatuses.Active &&
        DesiredVersion == version && SyncedVersion == version && SyncStatus == ClaimsSyncStatuses.Synced &&
        PendingActions == ClaimsSyncActions.None;
}
