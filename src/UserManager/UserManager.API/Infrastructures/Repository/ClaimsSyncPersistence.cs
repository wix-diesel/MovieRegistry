namespace UserManager.API.Infrastructures.Repository;

internal interface IClaimsSyncPersistence
{
    IClaimsSyncSession CreateSession();
}

internal interface IClaimsSyncSession : IAsyncDisposable
{
    Task OpenAsync(CancellationToken ct);
    Task<ClaimsSyncTarget?> ReadAsync(Guid userId, CancellationToken ct);
    Task<bool> TryLockAsync(string issuer, string uid, CancellationToken ct);
    Task<bool> SaveAsync(ClaimsSyncTarget target, CancellationToken ct);
    Task BeginFirebaseWriteAsync(long? version, CancellationToken ct) => Task.CompletedTask;
    Task EndFirebaseWriteAsync(CancellationToken ct) => Task.CompletedTask;
}

internal static class ClaimsSyncPersistence
{
    internal static Task<bool> HasResumeReceiptAsync(UserDataSession db, Guid userId, long version, CancellationToken ct) =>
        db.UserAuditLogs.AnyAsync(audit => audit.TargetUserId == userId && audit.IsOperationReceipt &&
            audit.Action == UserAuditActions.StatusChange && audit.BeforeState == UserStatuses.Suspended &&
            audit.AfterState == UserStatuses.Active && audit.DesiredVersion == version, ct);
}
