using System.Security.Cryptography;
using System.Text.Json;

namespace IdentityMigration.CLI;

/// <summary>DBを更新せずに移行計画と切替gateを作る。</summary>
internal static class MigrationPlanner
{
    internal static readonly string[] Kinds = ["Ownership", "MovieMemo", "SharingConsent", "SharingExclusion", "Wishlist", "MovieReview", "PersonReview"];

    internal static string Hash<T>(T value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));

    internal static MigrationReport Build(MigrationSnapshot snapshot, IReadOnlyCollection<Guid> newUsers,
        IReadOnlyCollection<OwnerPair> actual)
    {
        var problems = new List<MigrationProblem>();
        void Problem(string code, Guid id) => problems.Add(new(code, Hash(id)[..16]));
        var users = snapshot.Users.OrderBy(x => x.AppUserId).ToArray();
        var expected = users.Where(x => x.LegacyOid.HasValue)
            .Select(x => new OwnerPair(x.AppUserId, x.LegacyOid!.Value)).ToArray();
        var confirmedNew = newUsers.ToHashSet();
        var usersWithoutOid = users.Where(x => x.LegacyOid is null).Select(x => x.AppUserId).ToHashSet();
        var expectedSet = expected.ToHashSet();
        var actualSet = actual.ToHashSet();
        var foreignLegacyOwnerIds = expected.Where(x => x.AppUserId != x.DataOwnerId).Select(x => x.DataOwnerId).ToHashSet();
        var personalOwnerIds = snapshot.PersonalRows.Select(x => x.OwnerId).ToHashSet();
        foreach (var group in users.GroupBy(x => x.AppUserId).Where(x => x.Count() > 1)) Problem("DuplicateAppUserId", group.Key);
        foreach (var group in expected.GroupBy(x => x.DataOwnerId).Where(x => x.Count() > 1)) Problem("DuplicateLegacyOid", group.Key);
        foreach (var group in newUsers.GroupBy(x => x).Where(x => x.Count() > 1)) Problem("DuplicateNewUser", group.Key);
        foreach (var id in newUsers)
            if (id == Guid.Empty || !usersWithoutOid.Contains(id)) Problem("InvalidNewUser", id);
        foreach (var user in users)
        {
            if (user.AppUserId == Guid.Empty || user.LegacyOid == Guid.Empty) Problem("EmptyId", user.AppUserId);
            if (user.LegacyOid is null && !confirmedNew.Contains(user.AppUserId)) Problem("UnclassifiedUser", user.AppUserId);
            if (foreignLegacyOwnerIds.Contains(user.AppUserId)) Problem("CrossIdCollision", user.AppUserId);
            if (user.LegacyOid is not null && user.LegacyOid != user.AppUserId && personalOwnerIds.Contains(user.AppUserId))
                Problem("CanonicalPersonalDataCollision", user.AppUserId);
        }
        foreach (var group in actual.GroupBy(x => x.AppUserId).Where(x => x.Count() > 1)) Problem("DuplicateStoredAppUserId", group.Key);
        foreach (var group in actual.GroupBy(x => x.DataOwnerId).Where(x => x.Count() > 1)) Problem("DuplicateStoredOwner", group.Key);
        foreach (var pair in actual)
            if (!expectedSet.Contains(pair)) Problem("UnexpectedOrConflictingMapping", pair.AppUserId);
        var knownOwners = expected.Select(x => x.DataOwnerId).Concat(confirmedNew).ToHashSet();
        foreach (var id in personalOwnerIds)
            if (!knownOwners.Contains(id)) Problem("OrphanPersonalData", id);
        var personal = snapshot.PersonalRows.OrderBy(x => x.Kind).ThenBy(x => x.OwnerId).ThenBy(x => x.EntityId).ToArray();
        var personalByKind = personal.ToLookup(x => x.Kind);
        var countsByOwnerAndKind = personal.GroupBy(x => (x.OwnerId, x.Kind)).ToDictionary(x => x.Key, x => x.Count());
        var inventory = Kinds.Select(kind =>
        {
            var rows = personalByKind[kind].ToArray();
            return new DataInventory(kind, rows.Length, rows.Select(x => x.OwnerId).Distinct().Count(), Hash(rows));
        }).ToArray();
        var ownerInventory = knownOwners.Concat(personalOwnerIds).Distinct().Order()
            .Select(id => new OwnerInventory(id, Hash(id)[..16], Kinds.ToDictionary(kind => kind,
                kind => countsByOwnerAndKind.GetValueOrDefault((id, kind))))).ToArray();
        var missing = expected.Count(x => !actualSet.Contains(x));
        // 対応表の投入進捗は指紋へ含めず、中断後も同じ棚卸しに対して再実行できる。
        var fingerprint = Hash(new { Version = 1, Users = users, Personal = personal, NewUsers = newUsers.Order().ToArray() });
        return new(fingerprint, users.Length, expected, inventory, ownerInventory, problems.ToArray(), missing,
            problems.Count == 0, problems.Count == 0 && missing == 0);
    }
}
