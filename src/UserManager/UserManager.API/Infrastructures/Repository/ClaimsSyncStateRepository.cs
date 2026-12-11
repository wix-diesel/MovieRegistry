using Microsoft.EntityFrameworkCore;

namespace UserManager.API.Infrastructures.Repository;

/// <summary>同期予定をプロセス内キューへ移さず DB から再取得する。</summary>
public class ClaimsSyncStateRepository(UserDbContext context) : IClaimsSyncStateRepository
{
    /// <inheritdoc />
    public Task<ClaimsSyncState?> GetAsync(Guid userId, CancellationToken ct = default)
        => context.ClaimsSyncStates.SingleOrDefaultAsync(s => s.UserId == userId, ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<ClaimsSyncState>> GetDueAsync(DateTime now, int limit = 50, CancellationToken ct = default)
    {
        if (limit is < 1 or > 50)
            throw new ArgumentOutOfRangeException(nameof(limit));
        return await context.ClaimsSyncStates.AsNoTracking()
            .Where(s => s.Status != ClaimsSyncStatuses.Synced && (s.NextAttemptAt == null || s.NextAttemptAt <= now))
            .OrderBy(s => s.NextAttemptAt).ThenBy(s => s.UserId).Take(limit).ToListAsync(ct);
    }

    /// <inheritdoc />
    public void Add(ClaimsSyncState state) => context.ClaimsSyncStates.Add(state);
}
