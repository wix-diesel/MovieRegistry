using System.Data;
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Services;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests;

/// <summary>文書操作の検証、保存の原子性、排他を SQL Server で確認する。</summary>
public sealed class DocumentActionServiceSqlServerTests
{
    private static readonly DocumentActionSubmissionDto Terms = new("Terms", 1, "Agree", true);
    private static readonly DocumentActionSubmissionDto Privacy = new("Privacy", 1, "Acknowledge", true);
    private static readonly DateTime Initial = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private const string Source = "Registration";

    /// <summary>不足、不正な操作や確認値、重複、余分な文書を拒否し、有効な組だけを同じ DB 時刻で記録する。</summary>
    [SqlServerFact]
    public async Task RecordsOnlyTheExactConfirmedSet()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedDocumentsAsync(db, ct);
        var user = NewUser();
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        var service = CreateService(db);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        IReadOnlyList<DocumentActionSubmissionDto?>?[] invalid =
        [
            null, [], [Terms], [Terms, null], [Terms, Terms], [Terms, Terms with { Version = 2 }],
            [Terms, Privacy, Privacy], [Terms with { Kind = "terms" }, Privacy],
            [Terms, Privacy with { Action = "Agree" }], [Terms, Privacy with { Confirmed = false }],
            [Terms with { Version = 0 }, Privacy]
        ];
        foreach (var actions in invalid)
        {
            var rejected = await service.StageAsync(user.UserId, actions, Source, ct);
            Assert.Equal(FirebaseAdminUserErrorKind.Validation, Assert.IsType<FirebaseAdminUserError>(rejected.Error).Kind);
            Assert.Empty(db.DocumentActions.Local);
        }

        var clock = db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]");
        var start = await clock.SingleAsync(ct);
        var staged = await service.StageAsync(user.UserId, [Privacy, Terms], Source, ct);
        Assert.True(staged.IsSuccessful, staged.Error?.ToString());
        Assert.InRange(staged.Value, start, await clock.SingleAsync(ct));
        Assert.Equal(DateTimeKind.Utc, staged.Value.Kind);
        Assert.Empty(await db.DocumentActions.ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var saved = await db.DocumentActions.AsNoTracking().OrderBy(a => a.Kind).ToListAsync(ct);
        Assert.Collection(saved,
            a => Assert.Equal((Privacy.Kind, Privacy.Version, Privacy.Action), (a.Kind, a.Version, a.Action)),
            a => Assert.Equal((Terms.Kind, Terms.Version, Terms.Action), (a.Kind, a.Version, a.Action)));
        Assert.All(saved, a => Assert.Equal((user.UserId, staged.Value, Source), (a.UserId, a.ActedAt, a.Source)));
    }

    /// <summary>初版免除の操作を余分として拒否し、必要な片方だけを記録する。全対応後は空配列を受理する。</summary>
    [SqlServerFact]
    public async Task RespectsExistingExemptionsAndActions()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedDocumentsAsync(db, ct);
        var user = NewUser();
        db.Users.Add(user);
        db.InitialDocumentExemptions.Add(new() { UserId = user.UserId, Kind = "Terms" });
        await db.SaveChangesAsync(ct);

        var service = CreateService(db);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var extra = await service.StageAsync(user.UserId, [Terms, Privacy], Source, ct);
        Assert.Equal(FirebaseAdminUserErrorKind.Conflict, Assert.IsType<FirebaseAdminUserError>(extra.Error).Kind);
        Assert.Empty(db.DocumentActions.Local);

        var staged = await service.StageAsync(user.UserId, [Privacy], Source, ct);
        Assert.True(staged.IsSuccessful, staged.Error?.ToString());
        await db.SaveChangesAsync(ct);
        var covered = await service.StageAsync(user.UserId, [], Source, ct);
        Assert.True(covered.IsSuccessful, covered.Error?.ToString());
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var saved = Assert.Single(await db.DocumentActions.AsNoTracking().ToListAsync(ct));
        Assert.Equal((Privacy.Kind, staged.Value), (saved.Kind, saved.ActedAt));
    }

    /// <summary>現行版が片方でも欠落している間はもう片方も記録しない。</summary>
    [SqlServerFact]
    public async Task MissingCurrentVersionPreventsAllWrites()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        db.DocumentVersions.Add(Revision("Terms", 1, Initial));
        var user = NewUser();
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var result = await CreateService(db).StageAsync(user.UserId, [Terms], Source, ct);
        Assert.Equal(FirebaseAdminUserErrorKind.Unavailable, Assert.IsType<FirebaseAdminUserError>(result.Error).Kind);
        Assert.Empty(db.DocumentActions.Local);
    }

    /// <summary>片方の履歴を保存できない場合、もう片方の履歴と先に保存した招待登録の本人行も残らない。</summary>
    [SqlServerFact]
    public async Task ActionFailureRollsBackBothActionsAndNewUser()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedDocumentsAsync(db, ct);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE [DocumentActions] ADD CONSTRAINT [CK_Test_RejectPrivacy] CHECK ([Kind] <> N'Privacy');
            """, ct);
        var user = NewUser();
        await using (await db.Database.BeginTransactionAsync(ct))
        {
            db.Users.Add(user);
            await db.SaveChangesAsync(ct);
            var result = await CreateService(db).StageAsync(user.UserId, [Terms, Privacy], Source, ct);
            Assert.True(result.IsSuccessful, result.Error?.ToString());
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
            Assert.Contains("CK_Test_RejectPrivacy", error.InnerException!.Message);
        }

        await using var check = database.Open();
        Assert.Empty(await check.Users.ToListAsync(ct));
        Assert.Empty(await check.DocumentActions.ToListAsync(ct));
    }

    /// <summary>履歴を保存した後に呼び出し元の保存が失敗した場合も、どちらの履歴も残らない。</summary>
    [SqlServerFact]
    public async Task CallerFailureRollsBackAlreadySavedActions()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedDocumentsAsync(db, ct);
        var user = NewUser();
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE [Users] ADD CONSTRAINT [CK_Test_RejectName] CHECK ([UserName] <> N'禁止名');
            """, ct);

        await using (await db.Database.BeginTransactionAsync(ct))
        {
            var result = await CreateService(db).StageAsync(user.UserId, [Terms, Privacy], Source, ct);
            Assert.True(result.IsSuccessful, result.Error?.ToString());
            await db.SaveChangesAsync(ct);
            Assert.Equal(2, await db.DocumentActions.CountAsync(ct));
            user.UserName = "禁止名";
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
            Assert.Contains("CK_Test_RejectName", error.InnerException!.Message);
        }

        await using var check = database.Open();
        Assert.Equal("利用者", (await check.Users.SingleAsync(ct)).UserName);
        Assert.Empty(await check.DocumentActions.ToListAsync(ct));
    }

    /// <summary>文書ロックを待っている間に改定が施行された場合、旧版を含む一括送信を拒否する。</summary>
    [SqlServerFact]
    public async Task RejectsOldVersionAtEffectiveBoundaryAfterTakingLocks()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync();
        await using var blocker = database.Open();
        await SeedDocumentsAsync(blocker, ct);
        var user = NewUser();
        var boundary = Initial.AddDays(1);
        blocker.Users.Add(user);
        blocker.DocumentVersions.Add(Revision("Privacy", 2, boundary));
        await blocker.SaveChangesAsync(ct);

        await using var locked = await blocker.Database.BeginTransactionAsync(ct);
        await UserManagementUnitOfWork.LockDocumentVersionAsync(blocker, "Privacy", ct);
        var probe = new LockProbe { Now = boundary.AddTicks(-1) };
        await using var sender = OpenWithProbe(blocker, probe);
        await using var tx = await sender.Database.BeginTransactionAsync(ct);
        var send = CreateService(sender).StageAsync(user.UserId, [Terms, Privacy], Source, ct);
        await probe.PrivacyLockRequested.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        probe.Now = boundary;
        await locked.CommitAsync(ct);
        var rejected = await send;
        Assert.Equal(FirebaseAdminUserErrorKind.Conflict, Assert.IsType<FirebaseAdminUserError>(rejected.Error).Kind);
        Assert.Empty(sender.DocumentActions.Local);
        Assert.Empty(await sender.DocumentActions.ToListAsync(ct));

        var current = await CreateService(sender).StageAsync(user.UserId, [Terms, Privacy with { Version = 2 }], Source, ct);
        Assert.True(current.IsSuccessful, current.Error?.ToString());
        Assert.Equal(boundary, current.Value);
        await sender.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        var saved = await blocker.DocumentActions.AsNoTracking().ToListAsync(ct);
        Assert.Equal(2, saved.Count);
        Assert.Equal(2, Assert.Single(saved, a => a.Kind == "Privacy").Version);
    }

    /// <summary>同じ本人からの同時送信を直列化し、二回目の操作で初回日時を上書きしない。</summary>
    [SqlServerFact]
    public async Task ConcurrentSubmissionsKeepTheFirstTimestamps()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync();
        await using var first = database.Open();
        await SeedDocumentsAsync(first, ct);
        var user = NewUser();
        first.Users.Add(user);
        await first.SaveChangesAsync(ct);

        await using var firstTx = await first.Database.BeginTransactionAsync(ct);
        var firstResult = await CreateService(first).StageAsync(user.UserId, [Terms, Privacy], Source, ct);
        Assert.True(firstResult.IsSuccessful, firstResult.Error?.ToString());

        var probe = new LockProbe { Now = firstResult.Value.AddMinutes(1) };
        await using var second = OpenWithProbe(first, probe);
        await using var secondTx = await second.Database.BeginTransactionAsync(ct);
        var send = CreateService(second).StageAsync(user.UserId, [Privacy, Terms], "Reconfirmation", ct);
        await probe.UserLockRequested.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await first.SaveChangesAsync(ct);
        await firstTx.CommitAsync(ct);

        var rejected = await send;
        Assert.Equal(FirebaseAdminUserErrorKind.Conflict, Assert.IsType<FirebaseAdminUserError>(rejected.Error).Kind);
        Assert.Empty(second.DocumentActions.Local);
        var saved = await second.DocumentActions.AsNoTracking().ToListAsync(ct);
        Assert.Equal(2, saved.Count);
        Assert.All(saved, a => Assert.Equal((firstResult.Value, Source), (a.ActedAt, a.Source)));
    }

    private static DocumentActionService CreateService(UserDbContext db)
    {
        var identities = new UserIdentityRepository(db);
        return new(db, new DocumentStatusService(db, identities), identities);
    }

    private static UserDbContext OpenWithProbe(UserDbContext existing, LockProbe probe) =>
        new(new DbContextOptionsBuilder<UserDbContext>()
            .UseSqlServer(existing.Database.GetConnectionString()).AddInterceptors(probe).Options);

    private static User NewUser() => new() { UserId = Guid.NewGuid(), Email = "user@example.test", UserName = "利用者" };

    private static async Task SeedDocumentsAsync(UserDbContext db, CancellationToken ct)
    {
        db.DocumentVersions.AddRange(Revision("Terms", 1, Initial), Revision("Privacy", 1, Initial));
        await db.SaveChangesAsync(ct);
    }

    private static DocumentVersion Revision(string kind, int version, DateTime effectiveAt) => new()
    {
        Kind = kind, Version = version, Body = "本文", Changes = "変更点",
        PublishedAt = Initial, EffectiveAt = effectiveAt, RequiresAction = true
    };

    /// <summary>別接続がロックを要求した時点を通知し、その接続の DB 時刻を固定する。</summary>
    private sealed class LockProbe : DbCommandInterceptor
    {
        /// <summary>判定に使用する UTC 時刻。</summary>
        public DateTime Now { get; set; }

        /// <summary>本人行の取得要求。</summary>
        public TaskCompletionSource UserLockRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>プライバシーポリシーの共有ロック要求。</summary>
        public TaskCompletionSource PrivacyLockRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.Parameters.Cast<DbParameter>().Any(p => Equals(p.Value, "UserManager:DocumentVersions:Privacy")))
                PrivacyLockRequested.TrySetResult();
            return ValueTask.FromResult(result);
        }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("UPDLOCK", StringComparison.Ordinal))
                UserLockRequested.TrySetResult();
            if (command.CommandText.Contains("SYSUTCDATETIME()", StringComparison.Ordinal))
            {
                command.CommandText = command.CommandText.Replace("SYSUTCDATETIME()", "@fixedTime", StringComparison.Ordinal);
                command.Parameters.Add(new SqlParameter("@fixedTime", SqlDbType.DateTime2) { Value = Now });
            }
            return ValueTask.FromResult(result);
        }
    }
}
