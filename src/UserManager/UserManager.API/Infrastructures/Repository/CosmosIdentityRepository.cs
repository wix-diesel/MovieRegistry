namespace UserManager.API.Infrastructures.Repository;

internal sealed class CosmosIdentityRepository(UserDataSession db) : IUserIdentityRepository
{
    /// <inheritdoc />
    public Task<UserIdentity?> GetActiveFirebaseAsync(string issuer, string uid, CancellationToken ct = default) =>
        FindByUidAsync(db, issuer, uid, ct, active: true);

    /// <inheritdoc />
    public Task<UserIdentity?> GetActiveForUserAsync(Guid userId, CancellationToken ct = default) =>
        FindForUserAsync(db, userId, ct, track: true);

    /// <inheritdoc />
    public async Task AddAsync(UserIdentity identity, CancellationToken ct = default)
    {
        db.Add(identity);
        await db.SaveChangesAsync(ct);
    }

    internal static async Task<UserIdentity?> FindByUidAsync(UserDataSession db, string issuer, string uid,
        CancellationToken ct, bool active, bool track = false)
    {
        var identity = await db.FindUniqueAsync("issuer-uid", [issuer, uid],
            (UserIdentity i) => i.IdentityProvider == "Firebase" && i.Issuer == issuer && i.ExternalUserId == uid &&
                (!active || i.RevokedAt == null), ct, track);
        return identity is not null && identity.Issuer == issuer && identity.ExternalUserId == uid ? identity : null;
    }

    internal static Task<UserIdentity?> FindForUserAsync(UserDataSession db, Guid userId, CancellationToken ct, bool track = false) =>
        db.FindUniqueAsync("active-identity", [userId.ToString("D"), "Firebase"],
            (UserIdentity i) => i.UserId == userId && i.IdentityProvider == "Firebase" && i.RevokedAt == null, ct, track);
}
