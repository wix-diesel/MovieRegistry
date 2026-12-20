using Microsoft.EntityFrameworkCore;

namespace UserManager.API.Infrastructures.Repository;

/// <summary>メール照合や旧 OID へのフォールバックを行わない外部 ID リポジトリ。</summary>
public class UserIdentityRepository : IUserIdentityRepository
{
    private readonly UserDbContext _context;

    /// <summary>同じ業務トランザクションに参加するコンテキストを受け取る。</summary>
    public UserIdentityRepository(UserDbContext context) => _context = context;

    /// <inheritdoc />
    public async Task<UserIdentity?> GetActiveFirebaseAsync(string issuer, string uid, CancellationToken ct = default)
    {
        var identity = await _context.UserIdentities.AsNoTracking().SingleOrDefaultAsync(
            i => i.IdentityProvider == "Firebase" && i.Issuer == issuer && i.ExternalUserId == uid && i.RevokedAt == null, ct)
            .ConfigureAwait(false);
        // SQL の文字列比較で無視される末尾スペースも、認証 ID では区別する。
        return identity is not null
            && string.Equals(identity.IdentityProvider, "Firebase", StringComparison.Ordinal)
            && string.Equals(identity.Issuer, issuer, StringComparison.Ordinal)
            && string.Equals(identity.ExternalUserId, uid, StringComparison.Ordinal)
            ? identity : null;
    }

    /// <inheritdoc />
    public Task<UserIdentity?> GetActiveForUserAsync(Guid userId, CancellationToken ct = default)
        => _context.UserIdentities.SingleOrDefaultAsync(
            i => i.UserId == userId && i.IdentityProvider == "Firebase" && i.RevokedAt == null, ct);

    /// <inheritdoc />
    public async Task AddAsync(UserIdentity identity, CancellationToken ct = default)
    {
        _context.UserIdentities.Add(identity);
        await _context.SaveChangesAsync(ct).ConfigureAwait(false);
    }
}
