namespace UserManager.API.Infrastructures.Repository;

/// <summary>同期予定をプロセス内キューへ移さず DB から再取得する。</summary>
public class ClaimsSyncStateRepository(UserDataSession context) : IClaimsSyncStateRepository
{
    /// <inheritdoc />
    public Task<ClaimsSyncState?> GetAsync(Guid userId, CancellationToken ct = default)
        => context.FindAsync(UserDataKeys.Claims(userId), (ClaimsSyncState s) => s.UserId == userId, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ClaimsSyncState>> GetDueAsync(DateTime now, int limit = 50, CancellationToken ct = default)
    {
        if (limit is < 1 or > 50)
            throw new ArgumentOutOfRangeException(nameof(limit));
        return await context.QueryAsync((ClaimsSyncState s) => s.Status != ClaimsSyncStatuses.Synced &&
            (s.NextAttemptAt == null || s.NextAttemptAt <= now), ct,
            order: q => q.OrderBy(s => s.NextAttemptAt).ThenBy(s => s.UserId).Take(limit));
    }

    /// <inheritdoc />
    public void Add(ClaimsSyncState state) => context.ClaimsSyncStates.Add(state);
}
