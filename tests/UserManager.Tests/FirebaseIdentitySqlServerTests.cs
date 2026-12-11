using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using UserManager.API.Application.Mappers;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.Tests;

/// <summary>専用 SQL Server が明示された場合だけ実行する DB 結合テスト。</summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    /// <summary>接続先の未指定を成功扱いせず、スキップとして表示する。</summary>
    public SqlServerFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("USERMANAGER_TEST_SQLSERVER")))
            Skip = "専用 SQL Server 用の USERMANAGER_TEST_SQLSERVER が未設定です。";
    }
}

/// <summary>SQL Server の実制約・rowversion・既存行の移行を検証する。</summary>
public class FirebaseIdentitySqlServerTests
{
    private const string PreviousMigration = "20260613133811_ChangeUserPrimaryKeyToInternalGuid";
    private const string Issuer = "https://securetoken.google.com/fixture-project";

    /// <summary>接続なしで現行モデルと移行スナップショットの差分を検出する。</summary>
    [Fact]
    public void ModelSnapshot_MatchesRuntimeModel()
    {
        using var db = new UserDbContext(new DbContextOptionsBuilder<UserDbContext>()
            .UseSqlServer("Server=localhost;Database=unused;Integrated Security=true;TrustServerCertificate=true").Options);
        db.Database.HasPendingModelChanges().Should().BeFalse();
        var sql = db.GetService<IMigrator>().GenerateScript(PreviousMigration);
        sql.Should().Contain("rowversion").And.Contain("WHERE [RevokedAt] IS NULL");
        sql.Should().NotContain("UPDATE [Users] SET [UserId]");
    }

    /// <summary>内部 GUID・旧 OID・画像参照・過去監査の ID を維持して移行する。</summary>
    [SqlServerFact]
    public async Task Migration_PreservesExistingKeysThumbnailsAndLegacyAudit()
    {
        await using var database = await TestDatabase.CreateAsync(migrate: false);
        await using var db = database.Open();
        await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        var userId = Guid.NewGuid();
        var oid = Guid.NewGuid();
        var actorOid = Guid.NewGuid();
        var auditId = Guid.NewGuid();
        var thumbnail = $"thumbnails/{userId}";
        var now = DateTime.UtcNow;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [Users] ([UserId],[EntraObjectId],[Email],[UserName],[ThumbnailUrl],[Role],[Status],[CreatedAt],[UpdatedAt])
            VALUES ({userId},{oid},N' Contact@Example.test ',N'既存ユーザー',{thumbnail},N'User',N'Active',{now},{now})
            """);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [UserAuditLogs] ([Id],[ActorUserId],[TargetUserId],[Action],[Result],[CreatedAt])
            VALUES ({auditId},{actorOid},{oid},N'Create',N'Success',{now})
            """);

        await db.Database.MigrateAsync();

        var user = await db.Users.SingleAsync();
        user.UserId.Should().Be(userId);
        user.EntraObjectId.Should().Be(oid).And.NotBe(userId);
        user.ThumbnailUrl.Should().Be(thumbnail);
        var dto = new UserMapper().ToDto(user);
        dto.UserId.Should().Be(userId);
        dto.ThumbnailUrl.Should().StartWith($"/api/v1/users/{userId}/thumbnail");
        user.NormalizedEmail.Should().Be("CONTACT@EXAMPLE.TEST");
        user.RowVersion.Should().HaveCount(8);
        user.SessionValidAfter.Should().BeNull();
        (await db.UserIdentities.CountAsync()).Should().Be(0);
        var audit = await db.UserAuditLogs.SingleAsync();
        audit.ActorUserId.Should().Be(actorOid);
        audit.TargetUserId.Should().Be(oid);
        audit.ActorIdKind.Should().Be(UserAuditIdKinds.LegacyEntraOid);
        audit.TargetIdKind.Should().Be(UserAuditIdKinds.LegacyEntraOid);
        audit.OperationId.Should().BeNull();
        audit.DesiredVersion.Should().BeNull();

        var repository = new UserRepository(db);
        (await repository.GetByNormalizedEmailAsync(" contact@example.TEST "))!.UserId.Should().Be(userId);
        user.Email = " Changed@Example.test ";
        await repository.UpdateAsync(user);
        user.NormalizedEmail.Should().Be("CHANGED@EXAMPLE.TEST");

        db.Users.AddRange(MakeUser(), MakeUser());
        await db.SaveChangesAsync();
        (await db.Users.CountAsync(u => u.EntraObjectId == null)).Should().Be(2);
    }

    /// <summary>既存連絡先が正規化で衝突した場合は、値やスキーマを途中変更せず停止する。</summary>
    [SqlServerFact]
    public async Task Migration_WithNormalizedEmailCollision_RollsBackWithoutMerging()
    {
        await using var database = await TestDatabase.CreateAsync(migrate: false);
        await using var db = database.Open();
        await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();
        var oid1 = Guid.NewGuid();
        var oid2 = Guid.NewGuid();
        var now = DateTime.UtcNow;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [Users] ([UserId],[EntraObjectId],[Email],[UserName],[Role],[Status],[CreatedAt],[UpdatedAt])
            VALUES ({id1},{oid1},N'Case@example.test',N'一人目',N'User',N'Active',{now},{now}),
                   ({id2},{oid2},N'case@example.test',N'二人目',N'User',N'Active',{now},{now})
            """);

        var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync());
        error.Number.Should().Be(51000);
        var keys = await db.Database.SqlQuery<Guid>($"SELECT [UserId] AS [Value] FROM [Users]").ToListAsync();
        keys.Should().BeEquivalentTo(new[] { id1, id2 });
        (await db.Database.GetAppliedMigrationsAsync()).Should().NotContain("20261117010000_AddFirebaseIdentityFoundation");
        (await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name = N'UserIdentities'").SingleAsync()).Should().Be(0);
    }

    /// <summary>DB の既定照合順序が大文字小文字を区別しても正規化衝突を拒否する。</summary>
    [SqlServerFact]
    public async Task NormalizedEmail_RejectsInsertAndUpdateCollisions()
    {
        await using var database = await TestDatabase.CreateAsync();
        var first = MakeUser("Case@example.test");
        var second = MakeUser("other@example.test");
        await using (var db = database.Open())
        {
            db.Users.AddRange(first, second);
            await db.SaveChangesAsync();
        }
        await using (var db = database.Open())
        {
            db.Users.Add(MakeUser(" case@EXAMPLE.test "));
            await AssertUniqueViolationAsync(() => db.SaveChangesAsync());
        }
        await using (var db = database.Open())
        {
            var other = await db.Users.SingleAsync(u => u.UserId == second.UserId);
            other.Email = "case@example.test";
            await AssertUniqueViolationAsync(() => new UserRepository(db).UpdateAsync(other));
        }
        await using (var db = database.Open())
        {
            (await db.Users.SingleAsync(u => u.UserId == second.UserId)).Email.Should().Be("other@example.test");
        }
    }

    /// <summary>発行者と UID の一意性を失効後も維持し、UID の大文字小文字は区別する。</summary>
    [SqlServerFact]
    public async Task Identity_EnforcesIssuerUidUniquenessAndPreservesRevokedHistory()
    {
        await using var database = await TestDatabase.CreateAsync();
        var first = MakeUser();
        var second = MakeUser();
        var third = MakeUser();
        var fourth = MakeUser();
        await using (var db = database.Open())
        {
            db.Users.AddRange(first, second, third, fourth);
            db.UserIdentities.Add(MakeIdentity(first.UserId, "CaseUid"));
            await db.SaveChangesAsync();
        }
        await using (var db = database.Open())
        {
            await AssertUniqueViolationAsync(() => new UserIdentityRepository(db).AddAsync(MakeIdentity(second.UserId, "CaseUid")));
        }
        await using (var db = database.Open())
        {
            db.UserIdentities.Add(MakeIdentity(second.UserId, "caseuid"));
            db.UserIdentities.Add(MakeIdentity(third.UserId, "CaseUid", Issuer + "-other"));
            await db.SaveChangesAsync();
            var repository = new UserIdentityRepository(db);
            (await repository.GetActiveFirebaseAsync(Issuer, "caseuid"))!.UserId.Should().Be(second.UserId);
            (await repository.GetActiveFirebaseAsync(Issuer, "CaseUid ")).Should().BeNull();
            (await repository.GetActiveFirebaseAsync(Issuer + " ", "CaseUid")).Should().BeNull();
        }
        await using (var db = database.Open())
        {
            var identity = await db.UserIdentities.SingleAsync(i => i.UserId == first.UserId);
            identity.RevokedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
            (await new UserIdentityRepository(db).GetActiveFirebaseAsync(Issuer, "CaseUid")).Should().BeNull();
            await new UserIdentityRepository(db).AddAsync(MakeIdentity(first.UserId, "replacement"));
        }
        await using (var db = database.Open())
        {
            await AssertUniqueViolationAsync(() => new UserIdentityRepository(db).AddAsync(MakeIdentity(fourth.UserId, "CaseUid")));
        }
        await using (var db = database.Open())
        {
            (await db.UserIdentities.CountAsync(i => i.UserId == first.UserId)).Should().Be(2);
        }
    }

    /// <summary>別接続から同じユーザーへ同時に紐付けても有効行は一件だけとなる。</summary>
    [SqlServerFact]
    public async Task ConcurrentBinding_AllowsOnlyOneActiveFirebaseIdentityPerUser()
    {
        await using var database = await TestDatabase.CreateAsync();
        var user = MakeUser();
        await using (var db = database.Open())
        {
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> BindAsync(string uid, string issuer)
        {
            await using var db = database.Open();
            await start.Task;
            try
            {
                await new UserIdentityRepository(db).AddAsync(MakeIdentity(user.UserId, uid, issuer));
                return true;
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            {
                return false;
            }
        }
        var one = BindAsync("first-uid", Issuer);
        var two = BindAsync("second-uid", Issuer + "-other");
        start.SetResult();

        (await Task.WhenAll(one, two)).Should().BeEquivalentTo(new[] { true, false });
        await using var verify = database.Open();
        (await verify.UserIdentities.CountAsync(i => i.UserId == user.UserId && i.RevokedAt == null)).Should().Be(1);
    }

    /// <summary>異なるユーザーが同じ UID を同時に取得することも DB で拒否する。</summary>
    [SqlServerFact]
    public async Task ConcurrentUidBinding_AllowsOnlyOneOwner()
    {
        await using var database = await TestDatabase.CreateAsync();
        var first = MakeUser();
        var second = MakeUser();
        await using (var db = database.Open())
        {
            db.Users.AddRange(first, second);
            await db.SaveChangesAsync();
        }
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> BindAsync(Guid userId)
        {
            await using var db = database.Open();
            await start.Task;
            try
            {
                await new UserIdentityRepository(db).AddAsync(MakeIdentity(userId, "same-uid"));
                return true;
            }
            catch (DbUpdateException ex) when (ex.InnerException is SqlException { Number: 2601 or 2627 })
            {
                return false;
            }
        }
        var one = BindAsync(first.UserId);
        var two = BindAsync(second.UserId);
        start.SetResult();
        (await Task.WhenAll(one, two)).Should().BeEquivalentTo(new[] { true, false });
    }

    /// <summary>読取り後の別接続更新を rowversion で検出し、先行更新を上書きしない。</summary>
    [SqlServerFact]
    public async Task RowVersion_RejectsStaleTrackedAndDetachedUpdates()
    {
        await using var database = await TestDatabase.CreateAsync();
        var user = MakeUser();
        await using (var db = database.Open())
        {
            db.Users.Add(user);
            await db.SaveChangesAsync();
        }
        await using var first = database.Open();
        await using var second = database.Open();
        var current = await first.Users.SingleAsync();
        var stale = await second.Users.SingleAsync();
        var oldVersion = stale.RowVersion.ToArray();
        current.Status = UserStatuses.PendingActivation;
        current.SessionValidAfter = DateTime.UtcNow;
        await new UserRepository(first).UpdateAsync(current);
        current.RowVersion.Should().NotEqual(oldVersion);

        stale.UserName = "競合する変更";
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => new UserRepository(second).UpdateAsync(stale));
        second.ChangeTracker.Clear();
        await using var detachedContext = database.Open();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => new UserRepository(detachedContext).UpdateAsync(stale));
        await using var verify = database.Open();
        var saved = await verify.Users.SingleAsync();
        saved.Status.Should().Be(UserStatuses.PendingActivation);
        saved.SessionValidAfter.Should().NotBeNull();
        saved.UserName.Should().Be("テストユーザー");
    }

    /// <summary>拡張監査を同じ保存単位で保持し、監査の失敗時は業務更新も確定しない。</summary>
    [SqlServerFact]
    public async Task Audit_PreservesExplicitIdKindsAndParticipatesInTransaction()
    {
        await using var database = await TestDatabase.CreateAsync();
        var user = MakeUser();
        await using (var db = database.Open())
        {
            db.Users.Add(user);
            await db.SaveChangesAsync();
            user.Status = UserStatuses.Suspended;
            db.UserAuditLogs.Add(new UserAuditLog
            {
                ActorUserId = Guid.NewGuid(), TargetUserId = user.UserId,
                ActorIdKind = UserAuditIdKinds.InternalUserId, TargetIdKind = UserAuditIdKinds.InternalUserId,
                ActorFirebaseUid = "fixture-admin", Action = "FirebaseIdentityReplacementApproved",
                Result = "ConfirmedByAdministrator", OperationId = "fixture-operation", CorrelationId = "fixture-correlation",
                DesiredVersion = 42, VerificationMethod = "ManualApproval",
                BeforeState = "Active", AfterState = "Suspended",
            });
            await db.SaveChangesAsync();
        }
        await using (var db = database.Open())
        {
            var audit = await db.UserAuditLogs.SingleAsync();
            audit.TargetUserId.Should().Be(user.UserId);
            audit.ActorIdKind.Should().Be(UserAuditIdKinds.InternalUserId);
            audit.TargetIdKind.Should().Be(UserAuditIdKinds.InternalUserId);
            audit.DesiredVersion.Should().Be(42);
            audit.OperationId.Should().Be("fixture-operation");
            audit.CorrelationId.Should().Be("fixture-correlation");
            audit.ActorFirebaseUid.Should().Be("fixture-admin");
            audit.VerificationMethod.Should().Be("ManualApproval");
            audit.BeforeState.Should().Be("Active");
            audit.AfterState.Should().Be("Suspended");
            var saved = await db.Users.SingleAsync();
            saved.Status = UserStatuses.Active;
            db.UserAuditLogs.Add(new UserAuditLog
            {
                ActorUserId = Guid.NewGuid(), TargetUserId = user.UserId,
                Action = new string('x', 65), Result = "Success",
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        await using (var verify = database.Open())
        {
            (await verify.Users.SingleAsync()).Status.Should().Be(UserStatuses.Suspended);
            (await verify.UserAuditLogs.CountAsync()).Should().Be(1);
        }
    }

    /// <summary>未知のユーザーへの紐付けと、履歴を持つユーザーの物理削除を拒否する。</summary>
    [SqlServerFact]
    public async Task Identity_RejectsOrphansAndCascadingHistoryDeletion()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using (var db = database.Open())
        {
            db.UserIdentities.Add(MakeIdentity(Guid.NewGuid(), "orphan"));
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        var user = MakeUser();
        await using (var db = database.Open())
        {
            db.Users.Add(user);
            db.UserIdentities.Add(MakeIdentity(user.UserId, "retained"));
            await db.SaveChangesAsync();
        }
        await using (var db = database.Open())
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => new UserRepository(db).DeleteAsync(new User { UserId = user.UserId, RowVersion = user.RowVersion }));
        }
        await using (var verify = database.Open())
        {
            (await verify.UserIdentities.CountAsync()).Should().Be(1);
            (await verify.Users.CountAsync()).Should().Be(1);
        }
    }

    private static User MakeUser(string? email = null) => new()
    {
        UserId = Guid.NewGuid(), Email = email ?? $"fixture-{Guid.NewGuid():N}@example.test",
        UserName = "テストユーザー",
    };

    private static UserIdentity MakeIdentity(Guid userId, string uid, string issuer = Issuer) => new()
    {
        UserId = userId, Issuer = issuer, ExternalUserId = uid,
    };

    private static async Task AssertUniqueViolationAsync(Func<Task> action)
    {
        var error = await Assert.ThrowsAsync<DbUpdateException>(action);
        error.InnerException.Should().BeOfType<SqlException>().Which.Number.Should().BeOneOf(2601, 2627);
    }

    internal sealed class TestDatabase : IAsyncDisposable
    {
        private readonly string _connectionString;
        private TestDatabase(string connectionString) => _connectionString = connectionString;

        /// <summary>このテスト専用 DB への別コンテキストを生成する。</summary>
        public UserDbContext Open() => new(new DbContextOptionsBuilder<UserDbContext>()
            .UseSqlServer(_connectionString).Options);

        /// <summary>一意の新規 DB を作成し、指定した場合は最新まで移行する。</summary>
        public static async Task<TestDatabase> CreateAsync(bool migrate = true)
        {
            var connection = Environment.GetEnvironmentVariable("USERMANAGER_TEST_SQLSERVER")
                ?? throw new InvalidOperationException("専用 SQL Server が未設定です。");
            var builder = new SqlConnectionStringBuilder(connection)
            {
                InitialCatalog = "master", Pooling = false,
            };
            var databaseName = $"UserManager_{Guid.NewGuid():N}";
            await using (var admin = new SqlConnection(builder.ConnectionString))
            {
                await admin.OpenAsync();
                await using var command = admin.CreateCommand();
                command.CommandText = $"CREATE DATABASE [{databaseName}] COLLATE Latin1_General_100_BIN2";
                await command.ExecuteNonQueryAsync();
            }
            builder.InitialCatalog = databaseName;
            var database = new TestDatabase(builder.ConnectionString);
            try
            {
                if (migrate)
                {
                    await using var db = database.Open();
                    await db.Database.MigrateAsync();
                }
                return database;
            }
            catch
            {
                await database.DisposeAsync();
                throw;
            }
        }

        /// <summary>このテストが作成した DB だけを削除する。</summary>
        public async ValueTask DisposeAsync()
        {
            await using var db = Open();
            await db.Database.EnsureDeletedAsync();
        }
    }
}
