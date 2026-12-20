using IdentityMigration.CLI;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;
using MigrationProgram = IdentityMigration.CLI.Program;

namespace MovieCollector.Tests.Integration;

/// <summary>二つのfixture DBで移行CLIの照合・保全・拒否・中断復旧を検証する。</summary>
public sealed class IdentityMigrationCliTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>既定dry-runは両DBへ書かず、適用と再実行はGUID・全個人データ・画像参照を保つ。</summary>
    [Fact]
    public async Task DryRunApplyAndReplayPreserveAllPersonalDataAndIds()
    {
        await using var fixture = await Fixture.OpenAsync();
        var service = new IdentityMigrationService(fixture.Users, fixture.Collector);
        var plan = (await service.RunAsync([], ct: Ct)).Value;
        Assert.True(plan.CanApply);
        Assert.False(plan.CutoverReady);
        Assert.Equal(2, plan.MissingMappings);
        Assert.All(plan.PersonalData, x => Assert.Equal(1, x.Count));
        Assert.Empty(await fixture.Collector.LegacyUserDataOwners.ToListAsync(Ct));
        Assert.False(fixture.Users.ChangeTracker.HasChanges());
        Assert.False(fixture.Collector.ChangeTracker.HasChanges());
        var audit = new List<string>();
        var applied = await service.RunAsync([], plan.Fingerprint, audit.Add, Ct);
        Assert.True(applied.IsSuccessful);
        Assert.True(applied.Value.CutoverReady);
        Assert.Equal(plan.Fingerprint, applied.Value.Fingerprint);
        Assert.Equal(plan.PersonalData, applied.Value.PersonalData);
        Assert.Equal(new[] { "Validated", "CommitIntent", "CommittedAndVerified" }, audit);
        var original = await fixture.Collector.LegacyUserDataOwners.AsNoTracking().OrderBy(x => x.AppUserId).ToArrayAsync(Ct);
        fixture.Collector.ChangeTracker.Clear();
        Assert.True((await service.RunAsync([], plan.Fingerprint, _ => { }, Ct)).Value.CutoverReady);
        var replay = await fixture.Collector.LegacyUserDataOwners.AsNoTracking().OrderBy(x => x.AppUserId).ToArrayAsync(Ct);
        Assert.Equal(original.Select(x => (x.AppUserId, x.DataOwnerId, x.CreatedAt)), replay.Select(x => (x.AppUserId, x.DataOwnerId, x.CreatedAt)));
        var user = await fixture.Users.Users.AsNoTracking().SingleAsync(x => x.UserId == fixture.AppId, Ct);
        Assert.Equal(fixture.Oid, user.EntraObjectId);
        Assert.Equal($"users/{fixture.AppId}/thumbnail.webp", user.ThumbnailUrl);
    }

    /// <summary>全種類の孤立OIDを検出し、全件検証前の部分投入をしない。</summary>
    [Theory]
    [InlineData("Ownership")]
    [InlineData("MovieMemo")]
    [InlineData("SharingConsent")]
    [InlineData("SharingExclusion")]
    [InlineData("Wishlist")]
    [InlineData("MovieReview")]
    [InlineData("PersonReview")]
    public async Task OrphanInAnyPersonalTableBlocksEntireApply(string kind)
    {
        await using var fixture = await Fixture.OpenAsync();
        await fixture.AddPersonalAsync(Guid.NewGuid(), kind);
        var service = new IdentityMigrationService(fixture.Users, fixture.Collector);
        var plan = (await service.RunAsync([], ct: Ct)).Value;
        Assert.Contains(plan.Problems, x => x.Code == "OrphanPersonalData");
        Assert.False(plan.CanApply);
        Assert.False((await service.RunAsync([], plan.Fingerprint, _ => { }, Ct)).IsSuccessful);
        Assert.Empty(await fixture.Collector.LegacyUserDataOwners.ToListAsync(Ct));
    }

    /// <summary>同じEmailでもOIDのないユーザーへ孤立データを自動統合しない。</summary>
    [Fact]
    public async Task EmailMatchAloneNeverLinksAnOrphanOid()
    {
        await using var fixture = await Fixture.OpenAsync();
        var user = await fixture.Users.Users.SingleAsync(x => x.UserId == fixture.AppId, Ct);
        user.EntraObjectId = null;
        await fixture.Users.SaveChangesAsync(Ct);
        fixture.Users.ChangeTracker.Clear();
        var service = new IdentityMigrationService(fixture.Users, fixture.Collector);
        var plan = (await service.RunAsync([], ct: Ct)).Value;
        Assert.Contains(plan.Problems, x => x.Code == "UnclassifiedUser");
        Assert.Contains(plan.Problems, x => x.Code == "OrphanPersonalData");
        Assert.DoesNotContain(plan.ExpectedMappings, x => x.AppUserId == fixture.AppId);
        var explicitlyNew = (await service.RunAsync([fixture.AppId], ct: Ct)).Value;
        Assert.False(explicitlyNew.CanApply);
        Assert.Contains(explicitlyNew.Problems, x => x.Code == "OrphanPersonalData");
    }

    /// <summary>OIDなしは明示的な新規一覧が必要で、新規ユーザーの対応表は作らない。</summary>
    [Fact]
    public async Task NewUsersRequireExplicitClassificationAndGetNoLegacyMapping()
    {
        await using var fixture = await Fixture.OpenAsync();
        var id = Guid.NewGuid();
        fixture.Users.Add(Fixture.User(id, null));
        await fixture.Users.SaveChangesAsync(Ct);
        fixture.Users.ChangeTracker.Clear();
        var service = new IdentityMigrationService(fixture.Users, fixture.Collector);
        Assert.False((await service.RunAsync([], ct: Ct)).Value.CanApply);
        var plan = (await service.RunAsync([id], ct: Ct)).Value;
        Assert.True(plan.CanApply);
        Assert.True((await service.RunAsync([id], plan.Fingerprint, _ => { }, Ct)).Value.CutoverReady);
        Assert.False(await fixture.Collector.LegacyUserDataOwners.AnyAsync(x => x.AppUserId == id, Ct));
    }

    /// <summary>重複OID・GUID交差・既存対応の上書きをすべて適用前に拒否する。</summary>
    [Theory]
    [InlineData("duplicate")]
    [InlineData("cross")]
    [InlineData("overwrite")]
    [InlineData("canonical-data")]
    public async Task InvalidInventoryNeverCreatesMappings(string kind)
    {
        await using var fixture = await Fixture.OpenAsync();
        if (kind == "duplicate") fixture.Users.Add(Fixture.User(Guid.NewGuid(), fixture.Oid));
        if (kind == "cross") fixture.Users.Add(Fixture.User(fixture.Oid, Guid.NewGuid()));
        if (kind == "overwrite") fixture.Collector.Add(new LegacyUserDataOwner(fixture.AppId, Guid.NewGuid()));
        if (kind == "canonical-data") await fixture.AddPersonalAsync(fixture.AppId, "Wishlist");
        await fixture.Users.SaveChangesAsync(Ct);
        await fixture.Collector.SaveChangesAsync(Ct);
        fixture.Users.ChangeTracker.Clear();
        fixture.Collector.ChangeTracker.Clear();
        var count = await fixture.Collector.LegacyUserDataOwners.CountAsync(Ct);
        var service = new IdentityMigrationService(fixture.Users, fixture.Collector);
        var plan = (await service.RunAsync([], ct: Ct)).Value;
        Assert.False(plan.CanApply);
        Assert.False((await service.RunAsync([], plan.Fingerprint, _ => { }, Ct)).IsSuccessful);
        Assert.Equal(count, await fixture.Collector.LegacyUserDataOwners.CountAsync(Ct));
    }

    /// <summary>照合後に件数が同じまま値が変化しても指紋で検出する。</summary>
    [Fact]
    public async Task StaleFingerprintRejectsChangedPersonalContent()
    {
        await using var fixture = await Fixture.OpenAsync();
        var service = new IdentityMigrationService(fixture.Users, fixture.Collector);
        var plan = (await service.RunAsync([], ct: Ct)).Value;
        (await fixture.Collector.UserMovieMemos.SingleAsync(Ct)).Memo = "変更された値";
        await fixture.Collector.SaveChangesAsync(Ct);
        fixture.Collector.ChangeTracker.Clear();
        Assert.False((await service.RunAsync([], plan.Fingerprint, _ => { }, Ct)).IsSuccessful);
        Assert.Empty(await fixture.Collector.LegacyUserDataOwners.ToListAsync(Ct));
    }

    /// <summary>DB保存途中の障害で全件rollbackし、同じ指紋で再実行できる。</summary>
    [Fact]
    public async Task InterruptedSaveRollsBackAndReplayCompletes()
    {
        var interceptor = new InterruptSave();
        await using var fixture = await Fixture.OpenAsync(interceptor);
        var service = new IdentityMigrationService(fixture.Users, fixture.Collector);
        var plan = (await service.RunAsync([], ct: Ct)).Value;
        interceptor.Enabled = true;
        Assert.False((await service.RunAsync([], plan.Fingerprint, _ => { }, Ct)).IsSuccessful);
        Assert.Empty(await fixture.Collector.LegacyUserDataOwners.ToListAsync(Ct));
        interceptor.Enabled = false;
        Assert.True((await service.RunAsync([], plan.Fingerprint, _ => { }, Ct)).Value.CutoverReady);
    }

    /// <summary>既に一部だけ対応がある場合も、既存行を更新せず残りだけ投入できる。</summary>
    [Fact]
    public async Task PartialPriorRunResumesWithoutOverwritingMappings()
    {
        await using var fixture = await Fixture.OpenAsync();
        var service = new IdentityMigrationService(fixture.Users, fixture.Collector);
        var before = (await service.RunAsync([], ct: Ct)).Value;
        var pair = before.ExpectedMappings[0];
        var existing = new LegacyUserDataOwner(pair.AppUserId, pair.DataOwnerId);
        await new LegacyUserDataOwnerRepository(fixture.Collector).AddAsync(existing, Ct);
        fixture.Collector.ChangeTracker.Clear();
        var remaining = (await service.RunAsync([], ct: Ct)).Value;
        Assert.Equal(before.Fingerprint, remaining.Fingerprint);
        Assert.Equal(1, remaining.MissingMappings);
        Assert.False(remaining.CutoverReady);
        Assert.True((await service.RunAsync([], before.Fingerprint, _ => { }, Ct)).Value.CutoverReady);
        Assert.Equal(existing.CreatedAt, (await fixture.Collector.LegacyUserDataOwners.SingleAsync(x => x.AppUserId == pair.AppUserId, Ct)).CreatedAt);
    }

    /// <summary>監査intentの永続化に失敗した場合はDB確定を行わない。</summary>
    [Fact]
    public async Task AuditFailureBeforeCommitRollsBack()
    {
        await using var fixture = await Fixture.OpenAsync();
        var service = new IdentityMigrationService(fixture.Users, fixture.Collector);
        var plan = (await service.RunAsync([], ct: Ct)).Value;
        Assert.False((await service.RunAsync([], plan.Fingerprint, _ => throw new IOException("private-secret"), Ct)).IsSuccessful);
        Assert.Empty(await fixture.Collector.LegacyUserDataOwners.ToListAsync(Ct));
    }

    /// <summary>commit直後の出力障害は成功を返さず、再照合と冪等再実行で回復する。</summary>
    [Fact]
    public async Task LostCommitAcknowledgementIsRecoverable()
    {
        await using var fixture = await Fixture.OpenAsync();
        var service = new IdentityMigrationService(fixture.Users, fixture.Collector);
        var plan = (await service.RunAsync([], ct: Ct)).Value;
        Assert.False((await service.RunAsync([], plan.Fingerprint, state =>
        {
            if (state == "CommittedAndVerified") throw new IOException("private-secret");
        }, Ct)).IsSuccessful);
        Assert.True((await service.RunAsync([], ct: Ct)).Value.CutoverReady);
        Assert.True((await service.RunAsync([], plan.Fingerprint, _ => { }, Ct)).Value.CutoverReady);
    }

    /// <summary>不正なオプションや秘密に見える入力値をエラー出力へ反映しない。</summary>
    [Theory]
    [InlineData("--apply")]
    [InlineData("--unknown")]
    [InlineData("--expect")]
    public async Task InvalidArgumentsFailWithoutEchoingValues(string option)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(3, await MigrationProgram.ExecuteAsync([option, "private-token-value"], output, error));
        Assert.DoesNotContain("private-token-value", output.ToString() + error);
        Assert.Empty(output.ToString());
    }

    /// <summary>重複・空・未登録の新規IDを計画段階で拒否する。</summary>
    [Fact]
    public void PlannerRejectsInvalidExplicitNewUsers()
    {
        var id = Guid.NewGuid();
        var snapshot = new MigrationSnapshot([new(id, null, null)], []);
        Assert.False(MigrationPlanner.Build(snapshot, [id, id], []).CanApply);
        Assert.False(MigrationPlanner.Build(snapshot, [Guid.Empty], []).CanApply);
        Assert.False(MigrationPlanner.Build(snapshot, [Guid.NewGuid()], []).CanApply);
    }

    /// <summary>自己OIDの対応は許可し、同じOIDを他の内部IDも使う場合は重複と交差を両方報告する。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlannerDistinguishesSelfOwnedIdsFromForeignCollisions(bool sharedWithOtherUser)
    {
        var id = Guid.NewGuid();
        var users = new List<UserRow> { new(id, id, null) };
        if (sharedWithOtherUser) users.Add(new(Guid.NewGuid(), id, null));
        var report = MigrationPlanner.Build(new(users.ToArray(), []), [], [new(id, id)]);
        Assert.Equal(!sharedWithOtherUser, report.CanApply);
        Assert.Equal(!sharedWithOtherUser, report.CutoverReady);
        Assert.Equal(sharedWithOtherUser ? 1 : 0, report.MissingMappings);
        if (sharedWithOtherUser)
        {
            Assert.Contains(report.Problems, x => x.Code == "DuplicateLegacyOid");
            Assert.Contains(report.Problems, x => x.Code == "CrossIdCollision" && x.Reference == MigrationPlanner.Hash(id)[..16]);
        }
        else Assert.Empty(report.Problems);
    }

    /// <summary>多数の既存・新規ユーザーの集計と未投入判定が正しく、入力順を変えても指紋を維持する。</summary>
    [Fact]
    public void PlannerReconcilesLargeMixedInventoryWithStableCountsAndFingerprint()
    {
        const int legacyCount = 1500;
        const int newCount = 500;
        static Guid Id(int value) => new(value, 0, 0, new byte[8]);
        var users = Enumerable.Range(1, legacyCount).Select(i => new UserRow(Id(i), Id(10000 + i), null))
            .Concat(Enumerable.Range(1, newCount).Select(i => new UserRow(Id(20000 + i), null, null))).ToArray();
        var newUsers = users.Where(x => x.LegacyOid is null).Select(x => x.AppUserId).ToArray();
        var owners = users.Select(x => x.LegacyOid ?? x.AppUserId).ToArray();
        var rows = owners.Take(1000).SelectMany(owner => MigrationPlanner.Kinds.SelectMany(kind =>
            Enumerable.Range(1, 3).Select(entity => new PersonalRow(kind, owner, entity, "fixture-digest")))).ToArray();
        var actual = users.Take(750).Select(x => new OwnerPair(x.AppUserId, x.LegacyOid!.Value)).ToArray();
        var report = MigrationPlanner.Build(new(users, rows), newUsers, actual);
        Assert.True(report.CanApply);
        Assert.False(report.CutoverReady);
        Assert.Empty(report.Problems);
        Assert.Equal(legacyCount + newCount, report.UserCount);
        Assert.Equal(750, report.MissingMappings);
        Assert.Equal(legacyCount + newCount, report.Owners.Length);
        Assert.All(report.PersonalData, table => { Assert.Equal(3000, table.Count); Assert.Equal(1000, table.Owners); });
        var populated = owners.Take(1000).ToHashSet();
        Assert.All(report.Owners, owner => Assert.All(owner.Counts.Values, count => Assert.Equal(populated.Contains(owner.DataOwnerId) ? 3 : 0, count)));
        var reordered = MigrationPlanner.Build(new(users.Reverse().ToArray(), rows.Reverse().ToArray()), newUsers.Reverse().ToArray(), actual.Reverse().ToArray());
        Assert.Equal(report.Fingerprint, reordered.Fingerprint);
        Assert.Equal(report.PersonalData, reordered.PersonalData);
        Assert.Equal(report.MissingMappings, reordered.MissingMappings);
    }

    private sealed class InterruptSave : SaveChangesInterceptor
    {
        internal bool Enabled { get; set; }
        /// <inheritdoc />
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default) =>
            Enabled ? throw new OperationCanceledException() : ValueTask.FromResult(result);
    }

    private sealed class Fixture(TestUserDb users, MovieDbContext collector, Guid appId, Guid oid) : IAsyncDisposable
    {
        internal TestUserDb Users => users;
        internal MovieDbContext Collector => collector;
        internal Guid AppId => appId;
        internal Guid Oid => oid;

        internal static User User(Guid id, Guid? oid) => new()
        {
            UserId = id, EntraObjectId = oid, Email = "same-email@example.invalid", UserName = "fixture",
            ThumbnailUrl = $"users/{id}/thumbnail.webp"
        };

        internal static async Task<Fixture> OpenAsync(SaveChangesInterceptor? interceptor = null)
        {
            var users = new TestUserDb(new DbContextOptionsBuilder<UserDbContext>().UseSqlite("Data Source=:memory:").Options);
            var builder = new DbContextOptionsBuilder<MovieDbContext>().UseSqlite("Data Source=:memory:");
            if (interceptor is not null) builder.AddInterceptors(interceptor);
            var collector = new MovieDbContext(builder.Options);
            await users.Database.OpenConnectionAsync(Ct);
            await users.Database.EnsureCreatedAsync(Ct);
            await collector.Database.OpenConnectionAsync(Ct);
            await collector.Database.EnsureCreatedAsync(Ct);
            var fixture = new Fixture(users, collector, Guid.NewGuid(), Guid.NewGuid());
            users.AddRange(User(fixture.AppId, fixture.Oid), User(Guid.NewGuid(), Guid.NewGuid()));
            await users.SaveChangesAsync(Ct);
            foreach (var kind in MigrationPlanner.Kinds) await fixture.AddPersonalAsync(fixture.Oid, kind);
            users.ChangeTracker.Clear();
            collector.ChangeTracker.Clear();
            return fixture;
        }

        internal async Task AddPersonalAsync(Guid owner, string kind)
        {
            var movie = new Movie { Title = "移行fixture" };
            var person = new Person { Name = "移行fixture" };
            collector.AddRange(movie, person);
            await collector.SaveChangesAsync(Ct);
            collector.Add(kind switch
            {
                "Ownership" => (object)new UserMovieOwnership { UserId = owner, MovieId = movie.Id },
                "MovieMemo" => new UserMovieMemo { UserId = owner, MovieId = movie.Id, Memo = "保全するメモ" },
                "SharingConsent" => new MovieSharingConsent { UserId = owner, EnabledAtUtc = DateTime.UtcNow },
                "SharingExclusion" => new MovieSharingExclusion { UserId = owner, MovieId = movie.Id },
                "Wishlist" => new UserMovieWishlist { UserId = owner, MovieId = movie.Id },
                "MovieReview" => new UserMovieReview { UserId = owner, MovieId = movie.Id, Rating = 7 },
                _ => new UserPersonReview { UserId = owner, PersonId = person.Id, Rating = 8, InternalNote = "保全するメモ" }
            });
            await collector.SaveChangesAsync(Ct);
            collector.ChangeTracker.Clear();
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await collector.DisposeAsync();
            await users.DisposeAsync();
        }
    }

    /// <summary>照合CLIが読むUsers列だけを持つSQLite fixture。SQL固有の制約は既存の専用テストで検証する。</summary>
    private sealed class TestUserDb(DbContextOptions<UserDbContext> options) : UserDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            builder.Ignore<UserIdentity>();
            builder.Ignore<UserInvitation>();
            builder.Ignore<ClaimsSyncState>();
            builder.Ignore<UserAuditLog>();
            builder.Ignore<FriendCode>();
            builder.Ignore<FriendRegistration>();
            builder.Ignore<DocumentVersion>();
            builder.Ignore<DocumentAction>();
            builder.Ignore<InitialDocumentExemption>();
            builder.Entity<User>().HasKey(x => x.UserId);
            builder.Entity<User>().Property(x => x.UserId).ValueGeneratedNever();
            builder.Entity<User>().Ignore(x => x.NormalizedEmail);
        }
    }
}
