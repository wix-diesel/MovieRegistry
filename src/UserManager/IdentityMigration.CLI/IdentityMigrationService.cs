using System.Data;
using DotNext;
using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using UserManager.API.Infrastructures.Repository;

namespace IdentityMigration.CLI;

/// <summary>両DBを照合し、明示適用時だけCollectorの対応表を原子的に追加する。</summary>
internal sealed class IdentityMigrationService(UserDbContext users, MovieDbContext collector)
{
    internal async Task<Result<MigrationReport>> RunAsync(IReadOnlyCollection<Guid> newUsers,
        string? expectedFingerprint = null, Action<string>? journal = null, CancellationToken ct = default)
    {
        try
        {
            if (expectedFingerprint is null)
                return Result.FromValue(await PlanAsync(newUsers, ct));
            if (journal is null) throw new InvalidOperationException("AuditRequired");

            // UserManagerは読取り専用。分散transactionは使わず、保守停止中に両DBの読取範囲を保持する。
            await using var userTransaction = await users.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            await using var collectorTransaction = await collector.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
            var before = await PlanAsync(newUsers, ct);
            if (!before.CanApply) throw new InvalidOperationException("ValidationFailed");
            if (!string.Equals(before.Fingerprint, expectedFingerprint, StringComparison.Ordinal))
                throw new InvalidOperationException("InventoryChanged");
            journal("Validated");
            var actual = await ReadMappingsAsync(ct);
            foreach (var pair in before.ExpectedMappings.Except(actual))
                collector.LegacyUserDataOwners.Add(new LegacyUserDataOwner(pair.AppUserId, pair.DataOwnerId));
            journal("CommitIntent");
            await collector.SaveChangesAsync(ct);
            var after = await PlanAsync(newUsers, ct);
            var repository = new LegacyUserDataOwnerRepository(collector);
            var complete = await new LegacyUserDataOwnerResolver(repository).VerifyMigrationAsync(
                before.ExpectedMappings.Select(x => new LegacyUserDataOwner(x.AppUserId, x.DataOwnerId)).ToArray(), newUsers, ct);
            if (!after.CutoverReady || after.Fingerprint != before.Fingerprint || !complete.IsSuccessful || !complete.Value)
                throw new InvalidOperationException("PostVerificationFailed");
            // 読取りだけのUserManager transactionを先に終了し、Collectorへの確定だけを最後に行う。
            await userTransaction.CommitAsync(ct);
            await collectorTransaction.CommitAsync(ct);
            journal("CommittedAndVerified");
            return Result.FromValue(after);
        }
        catch (Exception ex)
        {
            collector.ChangeTracker.Clear();
            return Result.FromException<MigrationReport>(ex);
        }
    }

    private async Task<MigrationReport> PlanAsync(IReadOnlyCollection<Guid> newUsers, CancellationToken ct) =>
        MigrationPlanner.Build(await ReadSnapshotAsync(ct), newUsers, await ReadMappingsAsync(ct));

    private async Task<OwnerPair[]> ReadMappingsAsync(CancellationToken ct) =>
        await collector.LegacyUserDataOwners.AsNoTracking().Select(x => new OwnerPair(x.AppUserId, x.DataOwnerId)).ToArrayAsync(ct);

    private async Task<MigrationSnapshot> ReadSnapshotAsync(CancellationToken ct)
    {
        var sourceUsers = await users.Users.AsNoTracking()
            .Select(x => new UserRow(x.UserId, x.EntraObjectId, x.ThumbnailUrl)).ToArrayAsync(ct);
        var rows = new List<PersonalRow>();
        foreach (var row in await collector.UserMovieOwnerships.AsNoTracking().ToArrayAsync(ct))
            rows.Add(new("Ownership", row.UserId, row.MovieId, MigrationPlanner.Hash(new { row.UserId, row.MovieId, row.CreatedAt, row.UpdatedAt })));
        foreach (var row in await collector.UserMovieMemos.AsNoTracking().ToArrayAsync(ct))
            rows.Add(new("MovieMemo", row.UserId, row.MovieId, MigrationPlanner.Hash(new { row.UserId, row.MovieId, row.Memo })));
        foreach (var row in await collector.MovieSharingConsents.AsNoTracking().ToArrayAsync(ct))
            rows.Add(new("SharingConsent", row.UserId, 0, MigrationPlanner.Hash(new { row.UserId, row.EnabledAtUtc })));
        foreach (var row in await collector.MovieSharingExclusions.AsNoTracking().ToArrayAsync(ct))
            rows.Add(new("SharingExclusion", row.UserId, row.MovieId, MigrationPlanner.Hash(new { row.UserId, row.MovieId })));
        foreach (var row in await collector.UserMovieWishlists.AsNoTracking().ToArrayAsync(ct))
            rows.Add(new("Wishlist", row.UserId, row.MovieId, MigrationPlanner.Hash(new { row.UserId, row.MovieId, row.CreatedAt })));
        foreach (var row in await collector.UserMovieReviews.AsNoTracking().ToArrayAsync(ct))
            rows.Add(new("MovieReview", row.UserId, row.MovieId, MigrationPlanner.Hash(new { row.UserId, row.MovieId, row.Rating, row.CreatedAt, row.UpdatedAt })));
        foreach (var row in await collector.UserPersonReviews.AsNoTracking().ToArrayAsync(ct))
            rows.Add(new("PersonReview", row.UserId, row.PersonId, MigrationPlanner.Hash(new { row.UserId, row.PersonId, row.Rating, row.InternalNote, row.CreatedAt, row.UpdatedAt })));
        return new(sourceUsers, rows.ToArray());
    }
}
