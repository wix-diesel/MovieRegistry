using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Moq;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Integration;

/// <summary>SQLiteの実制約・移行と旧所有者解決の正常系・拒否系を検証する。</summary>
public sealed class LegacyUserDataOwnerTests
{
    private const string MappingMigration = "20261117035013_AddLegacyUserDataOwners";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>内部IDと異なる旧OIDを返し、新規ユーザーは内部IDを使う。再投入で作成日時を変えない。</summary>
    [Fact]
    public async Task ResolvesLegacyAndNewOwnersAndKeepsReplayImmutable()
    {
        await using var db = await OpenAsync();
        var repository = new LegacyUserDataOwnerRepository(db);
        var resolver = new LegacyUserDataOwnerResolver(repository);
        var mapping = new LegacyUserDataOwner(Guid.NewGuid(), Guid.NewGuid());
        Assert.False((await resolver.IsMigratedAsync(mapping.AppUserId, mapping.DataOwnerId, Ct)).Value);
        var stored = await repository.AddAsync(mapping, Ct);
        db.ChangeTracker.Clear();
        var replayed = await repository.AddAsync(new(mapping.AppUserId, mapping.DataOwnerId), Ct);
        Assert.Equal(stored.CreatedAt, replayed.CreatedAt);
        Assert.Single(await repository.GetAllAsync(Ct));
        Assert.True((await resolver.IsMigratedAsync(mapping.AppUserId, mapping.DataOwnerId, Ct)).Value);
        Assert.Equal(mapping.DataOwnerId, (await resolver.ResolveAsync(mapping.AppUserId, Ct)).Value);
        var newId = Guid.NewGuid();
        Assert.Equal(newId, (await resolver.ResolveAsync(newId, Ct)).Value);
        Assert.False((await resolver.IsMigratedAsync(mapping.AppUserId, newId, Ct)).IsSuccessful);
        Assert.True((await resolver.VerifyMigrationAsync([mapping], [newId], Ct)).Value);
    }

    /// <summary>旧OIDと内部IDが元から等しい既存ユーザーも再投入・完全性確認できる。</summary>
    [Fact]
    public async Task AcceptsIdenticalLegacyAndInternalIds()
    {
        await using var db = await OpenAsync();
        var repository = new LegacyUserDataOwnerRepository(db);
        var id = Guid.NewGuid();
        var mapping = new LegacyUserDataOwner(id, id);
        await repository.AddAsync(mapping, Ct);
        var resolver = new LegacyUserDataOwnerResolver(repository);
        Assert.Equal(id, (await resolver.ResolveAsync(id, Ct)).Value);
        Assert.True((await resolver.VerifyMigrationAsync([mapping], [], Ct)).Value);
    }

    /// <summary>所有者の二重割当・上書き・二列間のGUID衝突を拒否する。</summary>
    [Theory]
    [InlineData("overwrite")]
    [InlineData("duplicate-owner")]
    [InlineData("app-is-owner")]
    [InlineData("owner-is-app")]
    public async Task RejectsConflictingMappings(string kind)
    {
        await using var db = await OpenAsync();
        var repository = new LegacyUserDataOwnerRepository(db);
        var mapping = new LegacyUserDataOwner(Guid.NewGuid(), Guid.NewGuid());
        await repository.AddAsync(mapping, Ct);
        var appId = kind switch { "overwrite" => mapping.AppUserId, "app-is-owner" => mapping.DataOwnerId, _ => Guid.NewGuid() };
        var ownerId = kind switch { "duplicate-owner" => mapping.DataOwnerId, "owner-is-app" => mapping.AppUserId, _ => Guid.NewGuid() };
        await Assert.ThrowsAsync<InvalidOperationException>(() => repository.AddAsync(new(appId, ownerId), Ct));
        Assert.Single(await repository.GetAllAsync(Ct));
        var resolved = await new LegacyUserDataOwnerResolver(repository).ResolveAsync(mapping.DataOwnerId, Ct);
        Assert.False(resolved.IsSuccessful);
    }

    /// <summary>既に内部IDで作られた個人データを別の旧所有者へ切り替えない。</summary>
    [Theory]
    [InlineData("ownership")]
    [InlineData("memo")]
    [InlineData("sharing-consent")]
    [InlineData("sharing-exclusion")]
    [InlineData("wishlist")]
    [InlineData("review")]
    [InlineData("person-review")]
    public async Task RejectsRemappingExistingCanonicalPersonalData(string kind)
    {
        await using var db = await OpenAsync();
        var id = Guid.NewGuid();
        await SeedPersonalDataAsync(db, id, kind);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new LegacyUserDataOwnerRepository(db)
            .AddAsync(new(id, Guid.NewGuid()), Ct));
        Assert.Empty(await db.LegacyUserDataOwners.ToListAsync(Ct));
    }

    /// <summary>DBの主キーと所有者一意制約が、リポジトリを迂回した二重登録も拒否する。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DatabaseRejectsDuplicateKeys(bool duplicateAppId)
    {
        await using var db = await OpenAsync();
        var mapping = new LegacyUserDataOwner(Guid.NewGuid(), Guid.NewGuid());
        db.Add(mapping);
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        db.Add(new LegacyUserDataOwner(duplicateAppId ? mapping.AppUserId : Guid.NewGuid(),
            duplicateAppId ? Guid.NewGuid() : mapping.DataOwnerId));
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
    }

    /// <summary>空GUIDはエンティティを経由しないSQL投入でもDB制約で拒否する。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DatabaseRejectsEmptyIdentifiers(bool emptyAppId)
    {
        await using var db = await OpenAsync();
        var appId = emptyAppId ? Guid.Empty : Guid.NewGuid();
        var ownerId = emptyAppId ? Guid.NewGuid() : Guid.Empty;
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO LegacyUserDataOwners (AppUserId, DataOwnerId, CreatedAt) VALUES ({appId}, {ownerId}, {DateTimeOffset.UtcNow})", Ct));
    }

    /// <summary>追跡経由の所有者変更・作成日時変更・削除を同期と非同期の両方で拒否する。</summary>
    [Theory]
    [InlineData("DataOwnerId", false)]
    [InlineData("CreatedAt", true)]
    [InlineData("delete", false)]
    [InlineData("delete", true)]
    public async Task ContextRejectsMappingMutation(string mutation, bool synchronous)
    {
        await using var db = await OpenAsync();
        var mapping = new LegacyUserDataOwner(Guid.NewGuid(), Guid.NewGuid());
        db.Add(mapping);
        await db.SaveChangesAsync(Ct);
        if (mutation == "delete") db.Remove(mapping);
        else if (mutation == "CreatedAt") db.Entry(mapping).Property(x => x.CreatedAt).CurrentValue = mapping.CreatedAt.AddDays(1);
        else db.Entry(mapping).Property(x => x.DataOwnerId).CurrentValue = Guid.NewGuid();
        if (synchronous) Assert.Throws<InvalidOperationException>(() => db.SaveChanges());
        else await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
    }

    /// <summary>未投入・余分な対応・対応違い・ID交差・新規ID重複を完全性gateで拒否する。</summary>
    [Theory]
    [InlineData("missing")]
    [InlineData("unexpected")]
    [InlineData("mismatch")]
    [InlineData("duplicate-app")]
    [InlineData("duplicate-owner")]
    [InlineData("cross-id")]
    [InlineData("new-is-old")]
    [InlineData("new-is-app")]
    [InlineData("duplicate-new")]
    public async Task IntegrityGateRejectsIncompleteOrConflictingInventory(string kind)
    {
        await using var db = await OpenAsync();
        var mapping = new LegacyUserDataOwner(Guid.NewGuid(), Guid.NewGuid());
        var other = new LegacyUserDataOwner(Guid.NewGuid(), Guid.NewGuid());
        var repository = new LegacyUserDataOwnerRepository(db);
        if (kind != "missing") await repository.AddAsync(mapping, Ct);
        var expected = new List<LegacyUserDataOwner> { mapping };
        var newIds = new List<Guid>();
        switch (kind)
        {
            case "unexpected": expected.Clear(); break;
            case "mismatch": expected = [new(mapping.AppUserId, other.DataOwnerId)]; break;
            case "duplicate-app": expected.Add(new(mapping.AppUserId, other.DataOwnerId)); break;
            case "duplicate-owner": expected.Add(new(other.AppUserId, mapping.DataOwnerId)); break;
            case "cross-id": expected.Add(new(mapping.DataOwnerId, other.DataOwnerId)); break;
            case "new-is-old": newIds.Add(mapping.DataOwnerId); break;
            case "new-is-app": newIds.Add(mapping.AppUserId); break;
            case "duplicate-new": newIds = [other.AppUserId, other.AppUserId]; break;
        }
        Assert.False((await new LegacyUserDataOwnerResolver(repository).VerifyMigrationAsync(expected, newIds, Ct)).IsSuccessful);
    }

    /// <summary>個人テーブルの孤立所有者をそれぞれ検出し、新規ユーザー一覧も照合する。</summary>
    [Theory]
    [InlineData("ownership")]
    [InlineData("memo")]
    [InlineData("sharing-consent")]
    [InlineData("sharing-exclusion")]
    [InlineData("wishlist")]
    [InlineData("review")]
    [InlineData("person-review")]
    public async Task IntegrityGateDetectsOrphanedPersonalData(string kind)
    {
        await using var db = await OpenAsync();
        var id = Guid.NewGuid();
        await SeedPersonalDataAsync(db, id, kind);
        var resolver = new LegacyUserDataOwnerResolver(new LegacyUserDataOwnerRepository(db));
        Assert.False((await resolver.VerifyMigrationAsync([], [], Ct)).IsSuccessful);
        Assert.True((await resolver.VerifyMigrationAsync([], [id], Ct)).Value);
        Assert.Equal(id, (await resolver.ResolveAsync(id, Ct)).Value);
    }

    /// <summary>空ID・入力欠落・保存障害のときに内部IDへ黙ってフォールバックしない。</summary>
    [Fact]
    public async Task RejectsInvalidInputAndRepositoryFailure()
    {
        Assert.Throws<ArgumentException>(() => new LegacyUserDataOwner(Guid.Empty, Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => new LegacyUserDataOwner(Guid.NewGuid(), Guid.Empty));
        var repository = new Mock<ILegacyUserDataOwnerRepository>();
        repository.Setup(x => x.FindAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("テスト用のDB障害"));
        var resolver = new LegacyUserDataOwnerResolver(repository.Object);
        Assert.False((await resolver.ResolveAsync(Guid.Empty, Ct)).IsSuccessful);
        Assert.False((await resolver.ResolveAsync(Guid.NewGuid(), Ct)).IsSuccessful);
        Assert.False((await resolver.IsMigratedAsync(Guid.Empty, Guid.NewGuid(), Ct)).IsSuccessful);
        Assert.False((await resolver.IsMigratedAsync(Guid.NewGuid(), Guid.Empty, Ct)).IsSuccessful);
        Assert.False((await resolver.VerifyMigrationAsync(null!, [], Ct)).IsSuccessful);
        Assert.False((await resolver.VerifyMigrationAsync([], null!, Ct)).IsSuccessful);
        Assert.False((await resolver.VerifyMigrationAsync([], [Guid.Empty], Ct)).IsSuccessful);
    }

    /// <summary>所有者移行は対応表だけを追加し、既存の複合キーと所有者値を保全する。</summary>
    [Fact]
    public async Task MigrationPreservesExistingPersonalDataAndKeys()
    {
        await using var db = await OpenAsync();
        var mapping = new LegacyUserDataOwner(Guid.NewGuid(), Guid.NewGuid());
        foreach (var kind in new[] { "ownership", "memo", "wishlist", "review", "person-review" })
            await SeedPersonalDataAsync(db, mapping.DataOwnerId, kind);
        await db.Database.ExecuteSqlRawAsync("DROP TABLE LegacyUserDataOwners", Ct);
        var assembly = db.GetService<IMigrationsAssembly>();
        var migration = assembly.CreateMigration(assembly.Migrations[MappingMigration], db.Database.ProviderName!);
        var table = Assert.Single(migration.UpOperations.OfType<CreateTableOperation>());
        Assert.Equal("LegacyUserDataOwners", table.Name);
        Assert.Equal(2, migration.UpOperations.Count);
        Assert.IsType<CreateIndexOperation>(migration.UpOperations[1]);
        Assert.Throws<NotSupportedException>(() => migration.DownOperations);
        foreach (var command in db.GetService<IMigrationsSqlGenerator>().Generate(migration.UpOperations, db.Model))
            await db.Database.ExecuteSqlRawAsync(command.CommandText, Ct);
        await new LegacyUserDataOwnerRepository(db).AddAsync(mapping, Ct);
        db.ChangeTracker.Clear();
        Assert.Equal(mapping.DataOwnerId, Assert.Single(await db.UserMovieOwnerships.ToListAsync(Ct)).UserId);
        Assert.Equal(mapping.DataOwnerId, Assert.Single(await db.UserMovieMemos.ToListAsync(Ct)).UserId);
        Assert.Equal(mapping.DataOwnerId, Assert.Single(await db.UserMovieWishlists.ToListAsync(Ct)).UserId);
        Assert.Equal(mapping.DataOwnerId, Assert.Single(await db.UserMovieReviews.ToListAsync(Ct)).UserId);
        Assert.Equal(mapping.DataOwnerId, Assert.Single(await db.UserPersonReviews.ToListAsync(Ct)).UserId);
        foreach (var type in new[] { typeof(UserMovieOwnership), typeof(UserMovieMemo), typeof(UserMovieWishlist), typeof(UserMovieReview), typeof(UserPersonReview) })
        {
            var key = db.Model.FindEntityType(type)!.FindPrimaryKey()!;
            Assert.Equal(new[] { "UserId", type == typeof(UserPersonReview) ? "PersonId" : "MovieId" }, key.Properties.Select(x => x.Name));
        }
        Assert.Empty(db.Model.FindEntityType(typeof(LegacyUserDataOwner))!.GetForeignKeys());
    }

    /// <summary>SQL Server 向けのスナップショットに未反映の変更がなく、所有者移行は対応表だけを追加する。</summary>
    [Fact]
    public void SqlServerModelMatchesSnapshotAndMigrationOnlyAddsMapping()
    {
        using var db = new MovieDbContext(new DbContextOptionsBuilder<MovieDbContext>()
            .UseSqlServer("Server=unused;Database=fixture;Integrated Security=true;TrustServerCertificate=true").Options);
        Assert.False(db.Database.HasPendingModelChanges());
        var previousMigration = db.Database.GetMigrations().TakeWhile(id => id != MappingMigration).Last();
        var script = db.GetService<IMigrator>().GenerateScript(previousMigration, MappingMigration);
        Assert.Contains("CREATE TABLE [LegacyUserDataOwners]", script);
        Assert.Contains("CREATE UNIQUE INDEX [IX_LegacyUserDataOwners_DataOwnerId]", script);
        Assert.DoesNotContain("UPDATE ", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ALTER TABLE", script, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<MovieDbContext> OpenAsync()
    {
        var db = new MovieDbContext(new DbContextOptionsBuilder<MovieDbContext>().UseSqlite("Data Source=:memory:").Options);
        await db.Database.OpenConnectionAsync(Ct);
        await db.Database.EnsureCreatedAsync(Ct);
        return db;
    }

    private static async Task SeedPersonalDataAsync(MovieDbContext db, Guid ownerId, string kind)
    {
        var movie = new Movie { Title = "所有者移行fixture" };
        var person = new Person { Name = "所有者移行fixture" };
        db.AddRange(movie, person);
        await db.SaveChangesAsync(Ct);
        db.Add(kind switch
        {
            "ownership" => (object)new UserMovieOwnership { UserId = ownerId, MovieId = movie.Id },
            "memo" => new UserMovieMemo { UserId = ownerId, MovieId = movie.Id, Memo = "保持するメモ" },
            "sharing-consent" => new MovieSharingConsent { UserId = ownerId, EnabledAtUtc = DateTime.UtcNow },
            "sharing-exclusion" => new MovieSharingExclusion { UserId = ownerId, MovieId = movie.Id },
            "wishlist" => new UserMovieWishlist { UserId = ownerId, MovieId = movie.Id },
            "review" => new UserMovieReview { UserId = ownerId, MovieId = movie.Id, Rating = 7 },
            _ => new UserPersonReview { UserId = ownerId, PersonId = person.Id, Rating = 8, InternalNote = "保持するメモ" },
        });
        await db.SaveChangesAsync(Ct);
    }
}
