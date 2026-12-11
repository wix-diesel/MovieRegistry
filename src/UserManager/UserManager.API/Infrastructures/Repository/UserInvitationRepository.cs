using Microsoft.EntityFrameworkCore;

namespace UserManager.API.Infrastructures.Repository;

/// <summary>招待秘密値を受け取らず、DB 条件と rowversion で申請を排他する。</summary>
public class UserInvitationRepository(UserDbContext context) : IUserInvitationRepository
{
    /// <inheritdoc />
    public Task<UserInvitation?> GetAsync(Guid id, CancellationToken ct = default)
        => context.UserInvitations.SingleOrDefaultAsync(i => i.Id == id, ct);

    /// <inheritdoc />
    public Task<UserInvitation?> GetByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default)
    {
        ValidateHash(tokenHash);
        return context.UserInvitations.SingleOrDefaultAsync(i => i.TokenHash == tokenHash, ct);
    }

    /// <inheritdoc />
    public void Add(UserInvitation invitation)
    {
        ValidateHash(invitation.TokenHash);
        if (invitation.VerificationChallengeHash is not null)
            ValidateHash(invitation.VerificationChallengeHash);
        context.UserInvitations.Add(invitation);
    }

    /// <inheritdoc />
    public async Task<bool> TryClaimAsync(Guid id, byte[] expectedRowVersion, InvitationClaim claim, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);
        ArgumentNullException.ThrowIfNull(claim);
        ValidateHash(claim.ChallengeHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(claim.Issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(claim.FirebaseUid);
        ArgumentException.ThrowIfNullOrWhiteSpace(claim.Provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(claim.ProviderSubject);
        if (expectedRowVersion.Length != 8 || claim.VerificationExpiresAt <= claim.Now)
            throw new ArgumentException("rowversion または本人確認期限が不正です。");

        // ExecuteUpdate は追跡状態を更新しないため、呼出し側は結果を再取得して扱う。
        var updated = await context.UserInvitations
            .Where(i => i.Id == id && i.RowVersion == expectedRowVersion
                && i.ExpiresAt > claim.Now && i.RevokedAt == null && i.AcceptedAt == null
                && i.CandidateFirebaseUid == null)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(i => i.CandidateIssuer, claim.Issuer)
                .SetProperty(i => i.CandidateFirebaseUid, claim.FirebaseUid)
                .SetProperty(i => i.CandidateProvider, claim.Provider)
                .SetProperty(i => i.CandidateProviderSubject, claim.ProviderSubject)
                .SetProperty(i => i.CandidateUserName, claim.UserName)
                .SetProperty(i => i.CandidateEmailMatches, claim.EmailMatches)
                .SetProperty(i => i.ClaimedAt, claim.Now)
                .SetProperty(i => i.VerificationChallengeHash, claim.ChallengeHash)
                .SetProperty(i => i.VerificationExpiresAt, claim.VerificationExpiresAt), ct);
        var tracked = context.ChangeTracker.Entries<UserInvitation>().SingleOrDefault(e => e.Entity.Id == id);
        if (tracked is not null)
            tracked.State = EntityState.Detached;
        return updated == 1;
    }

    private static void ValidateHash(byte[] hash)
    {
        ArgumentNullException.ThrowIfNull(hash);
        if (hash.Length != 32)
            throw new ArgumentException("SHA-256 ハッシュは32バイトで指定してください。");
    }
}
