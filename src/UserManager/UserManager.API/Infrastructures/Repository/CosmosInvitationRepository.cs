using Microsoft.EntityFrameworkCore;

namespace UserManager.API.Infrastructures.Repository;

internal sealed class CosmosInvitationRepository(UserDataSession db) : IUserInvitationRepository
{
    /// <inheritdoc />
    public Task<UserInvitation?> GetAsync(Guid id, CancellationToken ct = default) =>
        db.FindAsync(UserDataKeys.Invite(id), (UserInvitation i) => i.Id == id, ct);

    /// <inheritdoc />
    public Task<UserInvitation?> GetByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default) =>
        FindByTokenAsync(db, tokenHash, ct);

    internal static Task<UserInvitation?> FindByTokenAsync(UserDataSession session, byte[] tokenHash, CancellationToken ct)
    {
        ValidateHash(tokenHash);
        if (session is SqlUserDataSession sql)
            return sql.FindInvitationTokenAsync(tokenHash, ct);
        return session.FindUniqueAsync("token", [Convert.ToBase64String(tokenHash)],
            (UserInvitation i) => i.TokenHash.SequenceEqual(tokenHash), ct);
    }

    /// <inheritdoc />
    public void Add(UserInvitation invitation)
    {
        ValidateHash(invitation.TokenHash);
        if (invitation.VerificationChallengeHash is { } hash)
            ValidateHash(hash);
        db.Add(invitation);
    }

    /// <inheritdoc />
    public async Task<bool> TryClaimAsync(Guid id, byte[] expectedRowVersion, InvitationClaim claim, CancellationToken ct = default)
    {
        ValidateHash(claim.ChallengeHash);
        ArgumentException.ThrowIfNullOrWhiteSpace(claim.Issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(claim.FirebaseUid);
        ArgumentException.ThrowIfNullOrWhiteSpace(claim.Provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(claim.ProviderSubject);
        if (claim.VerificationExpiresAt <= claim.Now)
            throw new ArgumentException("本人確認期限が不正です。", nameof(claim));

        try
        {
            await using var transaction = await db.BeginAsync(ct);
            var invitation = await GetAsync(id, ct);
            if (invitation is null || !invitation.RowVersion.AsSpan().SequenceEqual(expectedRowVersion) ||
                invitation.ExpiresAt <= claim.Now || invitation.RevokedAt is not null || invitation.AcceptedAt is not null ||
                invitation.CandidateFirebaseUid is not null)
                return false;

            db.RequireBefore(invitation.ExpiresAt);
            db.RequireBefore(claim.VerificationExpiresAt);
            invitation.CandidateIssuer = claim.Issuer;
            invitation.CandidateFirebaseUid = claim.FirebaseUid;
            invitation.CandidateProvider = claim.Provider;
            invitation.CandidateProviderSubject = claim.ProviderSubject;
            invitation.CandidateUserName = claim.UserName;
            invitation.CandidateEmailMatches = claim.EmailMatches;
            invitation.ClaimedAt = claim.Now;
            invitation.VerificationChallengeHash = claim.ChallengeHash;
            invitation.VerificationExpiresAt = claim.VerificationExpiresAt;
            await transaction.CommitAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    private static void ValidateHash(byte[] hash)
    {
        ArgumentNullException.ThrowIfNull(hash);
        if (hash.Length != 32)
            throw new ArgumentException("SHA-256 ハッシュは32バイトで指定してください。", nameof(hash));
    }
}
