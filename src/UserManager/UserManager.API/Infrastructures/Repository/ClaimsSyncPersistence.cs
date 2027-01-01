namespace UserManager.API.Infrastructures.Repository;

internal interface IClaimsSyncPersistence
{
    /// <summary>Claims 同期用の独立したセッションを作成する。</summary>
    IClaimsSyncSession CreateSession();
}

internal interface IClaimsSyncSession : IAsyncDisposable
{
    /// <summary>同期セッションを準備する。</summary>
    Task OpenAsync(CancellationToken ct);
    /// <summary>対象ユーザーと Claims の最新の同期状態を読み取る。</summary>
    Task<ClaimsSyncTarget?> ReadAsync(Guid userId, CancellationToken ct);
    /// <summary>発行者と UID の組に対する処理の排他を取得する。</summary>
    Task<bool> TryLockAsync(string issuer, string uid, CancellationToken ct);
    /// <summary>読み取り時の版が有効な場合に同期状態を確定する。</summary>
    Task<bool> SaveAsync(ClaimsSyncTarget target, CancellationToken ct);
    /// <summary>Firebase への書き込みが未確定であることを記録する。</summary>
    Task BeginFirebaseWriteAsync(long? version, CancellationToken ct) => Task.CompletedTask;
    /// <summary>Firebase への書き込みの結果を確認できたことを記録する。</summary>
    Task EndFirebaseWriteAsync(CancellationToken ct) => Task.CompletedTask;
}

internal static class ClaimsSyncPersistence
{
    internal static Task<bool> HasResumeReceiptAsync(UserDataSession db, Guid userId, long version, CancellationToken ct) =>
        db.UserAuditLogs.AnyAsync(audit => audit.TargetUserId == userId && audit.IsOperationReceipt &&
            audit.Action == UserAuditActions.StatusChange && audit.BeforeState == UserStatuses.Suspended &&
            audit.AfterState == UserStatuses.Active && audit.DesiredVersion == version, ct);
}
