using IdentityMigration.CLI;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Integration;

/// <summary>実SQL Serverの独立した二つのDBで、CLIのtransactionと冪等性を検証する。</summary>
public sealed class SqlServerIdentityMigrationTests
{
    /// <summary>実制約の下でdry-run・一括投入・保全・再投入・孤立拒否が成立する。</summary>
    [MigrationSqlServerFact]
    public async Task AppliesAndVerifiesAcrossTwoSqlServerDatabases()
    {
        var ct = TestContext.Current.CancellationToken;
        var connection = Environment.GetEnvironmentVariable("IDENTITY_MIGRATION_TEST_SQLSERVER")!;
        var suffix = Guid.NewGuid().ToString("N");
        var userBuilder = new SqlConnectionStringBuilder(connection) { InitialCatalog = $"IdentityMigration_Users_{suffix}" };
        var collectorBuilder = new SqlConnectionStringBuilder(connection) { InitialCatalog = $"IdentityMigration_Collector_{suffix}" };
        await using var users = new UserDbContext(new DbContextOptionsBuilder<UserDbContext>().UseSqlServer(userBuilder.ConnectionString).Options);
        await using var collector = new MovieDbContext(new DbContextOptionsBuilder<MovieDbContext>().UseSqlServer(collectorBuilder.ConnectionString).Options);
        try
        {
            await users.Database.EnsureCreatedAsync(ct);
            await collector.Database.EnsureCreatedAsync(ct);
            var app = Guid.NewGuid();
            var oid = Guid.NewGuid();
            var image = $"users/{app}/thumbnail.webp";
            users.Add(new User { UserId = app, EntraObjectId = oid, Email = "fixture@example.invalid", UserName = "fixture", ThumbnailUrl = image });
            await users.SaveChangesAsync(ct);
            var movie = new Movie { Title = "SQL移行fixture" };
            var person = new Person { Name = "SQL移行fixture" };
            collector.AddRange(movie, person);
            await collector.SaveChangesAsync(ct);
            collector.AddRange(new UserMovieOwnership { UserId = oid, MovieId = movie.Id },
                new UserMovieMemo { UserId = oid, MovieId = movie.Id, Memo = "保持" },
                new UserMovieWishlist { UserId = oid, MovieId = movie.Id },
                new UserMovieReview { UserId = oid, MovieId = movie.Id, Rating = 7 },
                new UserPersonReview { UserId = oid, PersonId = person.Id, Rating = 8, InternalNote = "保持" });
            await collector.SaveChangesAsync(ct);
            users.ChangeTracker.Clear();
            collector.ChangeTracker.Clear();
            var service = new IdentityMigrationService(users, collector);
            var plan = (await service.RunAsync([], ct: ct)).Value;
            Assert.True(plan.CanApply);
            Assert.False(plan.CutoverReady);
            Assert.Empty(await collector.LegacyUserDataOwners.ToListAsync(ct));
            var applied = await service.RunAsync([], plan.Fingerprint, _ => { }, ct);
            Assert.True(applied.IsSuccessful);
            Assert.True(applied.Value.CutoverReady);
            Assert.Equal(plan.Fingerprint, applied.Value.Fingerprint);
            Assert.Equal(plan.PersonalData, applied.Value.PersonalData);
            var mapping = await collector.LegacyUserDataOwners.AsNoTracking().SingleAsync(ct);
            collector.ChangeTracker.Clear();
            Assert.True((await service.RunAsync([], plan.Fingerprint, _ => { }, ct)).Value.CutoverReady);
            Assert.Equal(mapping.CreatedAt, (await collector.LegacyUserDataOwners.AsNoTracking().SingleAsync(ct)).CreatedAt);
            var user = await users.Users.AsNoTracking().SingleAsync(ct);
            Assert.Equal(app, user.UserId);
            Assert.Equal(oid, user.EntraObjectId);
            Assert.Equal(image, user.ThumbnailUrl);
            collector.Add(new UserMovieWishlist { UserId = Guid.NewGuid(), MovieId = movie.Id });
            await collector.SaveChangesAsync(ct);
            collector.ChangeTracker.Clear();
            var invalid = (await service.RunAsync([], ct: ct)).Value;
            Assert.Contains(invalid.Problems, x => x.Code == "OrphanPersonalData");
            Assert.False((await service.RunAsync([], invalid.Fingerprint, _ => { }, ct)).IsSuccessful);
            Assert.Single(await collector.LegacyUserDataOwners.ToListAsync(ct));
        }
        finally
        {
            await collector.Database.EnsureDeletedAsync(CancellationToken.None);
            await users.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }
}

/// <summary>接続を明示した使い捨てDBテストだけを実行する。</summary>
internal sealed class MigrationSqlServerFactAttribute : FactAttribute
{
    /// <summary>実DBを指定しない通常ジョブではスキップを明示する。</summary>
    public MigrationSqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("IDENTITY_MIGRATION_TEST_SQLSERVER")))
            Skip = "IDENTITY_MIGRATION_TEST_SQLSERVERが未指定のため実SQL Server検証は未実施。";
    }
}
