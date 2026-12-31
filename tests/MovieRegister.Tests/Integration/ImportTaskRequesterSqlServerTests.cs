using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Infrastructures.Repository;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures;

namespace MovieRegister.Tests.Integration;

/// <summary>旧タスクの保存と所有者補完を SQL Server で検証する。</summary>
public sealed class ImportTaskRequesterSqlServerTests
{
    private const string PreviousMigration = "20261108000000_AddImportProcessingLeases";
    private const string ConnectionVariable = "REGISTER_TEST_SQLSERVER";

    /// <summary>モデルとマイグレーションの整合性、および旧列を残すことを検証する。</summary>
    [Fact]
    public void MigrationAddsRequesterWithoutChangingLegacyRows()
    {
        using var db = CreateContext("Server=localhost;Database=unused;Integrated Security=true");
        Assert.False(db.Database.HasPendingModelChanges());
        var sql = db.GetService<IMigrator>().GenerateScript(PreviousMigration);
        Assert.Contains("DEFAULT N'Unknown'", sql);
        Assert.Contains("[RequestedByAppUserId] uniqueidentifier NULL", sql);
        Assert.Contains("[RequestedByClientId] uniqueidentifier NULL", sql);
        Assert.Contains("[RequestedClaimsVersion] bigint NULL", sql);
        Assert.DoesNotContain("DROP COLUMN", sql);
        Assert.DoesNotContain("UPDATE [ImportTasks]", sql);
    }

    /// <summary>既存履歴を移行し、照合済みタスクだけを冪等に補完する。不一致のバッチは全体を取り消す。</summary>
    [RegisterSqlServerFact]
    public async Task BackfillPreservesHistoryAndAppliesOnlyVerifiedMappings()
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable(ConnectionVariable))
        {
            InitialCatalog = $"register_595_{Guid.NewGuid():N}"
        };
        await using var db = CreateContext(connection.ConnectionString);
        try
        {
            await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            await db.Database.OpenConnectionAsync();
            var verified = Guid.NewGuid();
            var unknown = Guid.NewGuid();
            var legacyOid = Guid.NewGuid();
            var otherGuid = Guid.NewGuid();
            var userId = Guid.NewGuid();
            var now = DateTime.UtcNow;
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO dbo.ImportTasks (TaskId, Status, PayloadFilePath, CreatedAt, UpdatedAt, RequestedByUserId, Results)
                VALUES ({verified}, N'Completed', N'first.json', {now}, {now}, {legacyOid}, N'[]'),
                       ({unknown}, N'Ready', N'second.json', {now}, {now}, {otherGuid}, NULL)
                """);
            await db.Database.MigrateAsync();

            var tasks = await db.ImportTasks.AsNoTracking().ToListAsync();
            Assert.Equal(2, tasks.Count);
            Assert.All(tasks, task => Assert.Equal(ImportTaskActorKind.Unknown, task.ActorKind));

            await db.Database.ExecuteSqlRawAsync("""
                CREATE TABLE #VerifiedImportTaskOwners (
                    TaskId uniqueidentifier NOT NULL PRIMARY KEY,
                    LegacyOid uniqueidentifier NOT NULL,
                    AppUserId uniqueidentifier NOT NULL
                );
                """);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO #VerifiedImportTaskOwners (TaskId, LegacyOid, AppUserId)
                VALUES ({verified}, {legacyOid}, {userId}), ({unknown}, {legacyOid}, {userId});
                """);

            var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,
                "backfill-register-import-task-owners.sql"));
            var mismatch = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(script));
            Assert.Equal(51002, mismatch.Number);
            Assert.False(await db.ImportTasks.AnyAsync(task => task.RequestedByAppUserId != null));

            await db.Database.ExecuteSqlAsync($"DELETE FROM #VerifiedImportTaskOwners WHERE TaskId = {unknown}");
            await db.Database.ExecuteSqlRawAsync(script);
            await db.Database.ExecuteSqlRawAsync(script);

            tasks = await db.ImportTasks.AsNoTracking().ToListAsync();
            Assert.Equal(2, tasks.Count);
            var linked = Assert.Single(tasks, task => task.TaskId == verified);
            Assert.Equal(ImportTaskActorKind.Human, linked.ActorKind);
            Assert.Equal(userId, linked.RequestedByAppUserId);
            Assert.Equal(legacyOid, linked.RequestedByUserId);
            Assert.Null(linked.RequestedClaimsVersion);
            Assert.Null(linked.RequestedByClientId);
            Assert.Equal(ImportTaskStatus.Completed, linked.Status);
            Assert.Equal("[]", linked.Results);
            Assert.Equal("first.json", linked.PayloadFilePath);
            var unlinked = Assert.Single(tasks, task => task.TaskId == unknown);
            Assert.Equal(ImportTaskActorKind.Unknown, unlinked.ActorKind);
            Assert.Equal(otherGuid, unlinked.RequestedByUserId);
            Assert.Null(unlinked.RequestedByAppUserId);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
            await db.Database.EnsureDeletedAsync();
        }
    }

    /// <summary>新規入力と状態を同時に確定し、一覧 SQL は入力テーブルを読まないことを検証する。</summary>
    [RegisterSqlServerFact]
    public async Task DurablePayloadUsesAtomicWritesAndLeaseScopedReads()
    {
        var capture = new CommandCapture();
        var contexts = CreatePayloadContexts(capture);
        await using var db = contexts.CreateDbContext();
        try
        {
            await db.Database.MigrateAsync();
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE [ImportPayloads] ADD CHECK (DATALENGTH([Json]) > 0)");
            var repository = new ImportTaskRepository(contexts);
            var requester = new ImportTaskRequester(ImportTaskActorKind.Human, AppUserId: Guid.NewGuid(), ClaimsVersion: 1);
            var task = NewTask(requester, ImportTaskStatus.Ready);
            var ct = CancellationToken.None;
            await Assert.ThrowsAsync<DbUpdateException>(() => repository.CreateAsync(task, [], ct));
            Assert.False(await db.ImportTasks.AnyAsync(t => t.TaskId == task.TaskId));
            Assert.Empty(await db.ImportPayloads.ToListAsync());

            var bytes = """{"type":"plaintext","plainText":"1399","duplicateMode":"Update"}"""u8.ToArray();
            await repository.CreateAsync(task, bytes, ct);
            var owner = ImportTaskAccess.ForOwner(requester);
            var other = ImportTaskAccess.ForOwner(requester with { AppUserId = Guid.NewGuid() });
            capture.Commands.Clear();
            Assert.Single(await repository.GetAllAsync(owner, ct));
            var listSql = Assert.Single(capture.Commands);
            Assert.DoesNotContain("ImportPayloads", listSql);
            Assert.DoesNotContain("[Json]", listSql);
            Assert.False(await repository.TryCancelAsync(task.TaskId, other, ct));
            Assert.True(await db.ImportPayloads.AnyAsync());

            var oldLease = Guid.NewGuid();
            Assert.True(await repository.TryStartAsync(task.TaskId, oldLease, ct));
            await db.ImportTasks.Where(t => t.TaskId == task.TaskId).ExecuteUpdateAsync(update =>
                update.SetProperty(t => t.ProcessingLeaseExpiresAt, DateTime.UtcNow.AddMinutes(-1)));
            var restarted = new ImportTaskRepository(contexts);
            Assert.Null(await restarted.LoadPayloadAsync(task.TaskId, oldLease, ct));
            task.Status = ImportTaskStatus.Completed;
            Assert.False(await restarted.CompleteProcessingAsync(task, oldLease, false, ct));
            var newLease = Guid.NewGuid();
            Assert.True(await restarted.TryStartAsync(task.TaskId, newLease, ct));
            Assert.Null(await restarted.LoadPayloadAsync(task.TaskId, oldLease, ct));
            Assert.Equal(bytes, await restarted.LoadPayloadAsync(task.TaskId, newLease, ct));
            Assert.True(await restarted.CompleteProcessingAsync(task, newLease, false, ct));
            Assert.Empty(await db.ImportPayloads.ToListAsync());

            var canceled = NewTask(requester, ImportTaskStatus.Ready);
            await repository.CreateAsync(canceled, bytes, ct);
            Assert.True(await restarted.TryCancelAsync(canceled.TaskId, owner, ct));
            Assert.Equal(ImportTaskStatus.Canceled, (await restarted.GetAsync(canceled.TaskId, ct))!.Status);
            Assert.Empty(await db.ImportPayloads.ToListAsync());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    /// <summary>SQL Server で異なるタスクが同時に起動されても、一方だけが処理リースを取得する。</summary>
    [RegisterSqlServerFact]
    public async Task ParallelTaskStartsUseOneGlobalLease()
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable(ConnectionVariable))
        {
            InitialCatalog = $"register_parallel_{Guid.NewGuid():N}"
        };
        var contexts = new ContextFactory(new DbContextOptionsBuilder<ImportTaskDbContext>().UseSqlServer(connection.ConnectionString).Options);
        await using var db = contexts.CreateDbContext();
        var ct = CancellationToken.None;
        try
        {
            await db.Database.MigrateAsync(ct);
            var repository = new ImportTaskRepository(contexts);
            var requester = new ImportTaskRequester(ImportTaskActorKind.Human, AppUserId: Guid.NewGuid(), ClaimsVersion: 1);
            var first = NewTask(requester, ImportTaskStatus.Ready);
            var second = NewTask(requester, ImportTaskStatus.Ready);
            await repository.CreateAsync(first, "{}"u8.ToArray(), ct);
            await repository.CreateAsync(second, "{}"u8.ToArray(), ct);
            var firstLease = Guid.NewGuid();
            var secondLease = Guid.NewGuid();

            var started = await Task.WhenAll(repository.TryStartAsync(first.TaskId, firstLease, ct),
                repository.TryStartAsync(second.TaskId, secondLease, ct));
            Assert.Single(started, active => active);

            var winner = started[0] ? first.TaskId : second.TaskId;
            var winnerLease = started[0] ? firstLease : secondLease;
            var waiting = started[0] ? second.TaskId : first.TaskId;
            Assert.False(await repository.TryStartAsync(waiting, Guid.NewGuid(), ct));
            await repository.ReleaseLeaseAsync(winner, winnerLease, null, false, ct);
            Assert.True(await repository.TryStartAsync(waiting, Guid.NewGuid(), ct));
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    /// <summary>同じ作成日時でも100件ずつ取得でき、復旧照会は必要な列と実行可能な行だけを取得します。</summary>
    [RegisterSqlServerFact]
    public async Task MaintenanceQueriesPageWithoutMissingTasksAtSameTimestamp()
    {
        var capture = new CommandCapture();
        var contexts = CreatePayloadContexts(capture);
        await using var db = contexts.CreateDbContext();
        try
        {
            await db.Database.MigrateAsync();
            var now = DateTime.UtcNow;
            var recovery = Enumerable.Range(0, 105).Select(i => new ImportTask
            {
                TaskId = Guid.NewGuid(), CreatedAt = now, Status = i < 100 ? ImportTaskStatus.Ready : ImportTaskStatus.InProgress,
                ProcessingLeaseExpiresAt = i == 100 ? null : now.AddSeconds(-1), Results = "[]"
            }).ToArray();
            var canceled = Enumerable.Range(0, 105).Select(i => new ImportTask
            {
                TaskId = Guid.NewGuid(), CreatedAt = now, Status = ImportTaskStatus.Canceled, PayloadFilePath = $"{i}.json"
            }).ToArray();
            db.ImportTasks.AddRange(recovery);
            db.ImportTasks.AddRange(canceled);
            db.ImportTasks.Add(new ImportTask { TaskId = Guid.NewGuid(), CreatedAt = now, Status = ImportTaskStatus.Canceled });
            db.ImportTasks.Add(new ImportTask
            {
                TaskId = Guid.NewGuid(), CreatedAt = now, Status = ImportTaskStatus.InProgress, ProcessingLeaseExpiresAt = now.AddMinutes(1)
            });
            await db.SaveChangesAsync();

            capture.Commands.Clear();
            var repository = new ImportTaskRepository(contexts);
            var ct = CancellationToken.None;
            var first = await repository.GetRecoveryCandidatesAsync(now, null, ct);
            var second = await repository.GetRecoveryCandidatesAsync(now, new(first[^1].CreatedAt, first[^1].TaskId), ct);
            Assert.Equal(100, first.Count);
            Assert.Equal(5, second.Count);
            Assert.Equal(recovery.Select(t => t.TaskId).Order(), first.Concat(second).Select(t => t.TaskId).Order());
            Assert.All(capture.Commands, sql =>
            {
                Assert.Contains("TOP(", sql);
                Assert.DoesNotContain("[PayloadFilePath]", sql);
                Assert.DoesNotContain("[Results]", sql);
                Assert.DoesNotContain("[ImportPayloads]", sql);
            });

            var firstCanceled = await repository.GetCanceledWithPayloadAsync(null, ct);
            var secondCanceled = await repository.GetCanceledWithPayloadAsync(new(firstCanceled[^1].CreatedAt, firstCanceled[^1].TaskId), ct);
            Assert.Equal(100, firstCanceled.Count);
            Assert.Equal(5, secondCanceled.Count);
            Assert.Equal(canceled.Select(t => t.TaskId).Order(), firstCanceled.Concat(secondCanceled).Select(t => t.TaskId).Order());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    /// <summary>旧ファイルを保持したまま、読み取れる未完了タスクを移し、欠落したファイルの復旧後に再実行できる。</summary>
    [RegisterSqlServerFact]
    public async Task LegacyMigrationPreservesSourceAndCanResumeAfterMissingFile()
    {
        var contexts = CreatePayloadContexts(new CommandCapture());
        await using var db = contexts.CreateDbContext();
        var root = Directory.CreateTempSubdirectory("register-legacy-");
        try
        {
            await db.GetService<IMigrator>().MigrateAsync("20261119060607_AddImportTaskRequester");
            var requester = new ImportTaskRequester(ImportTaskActorKind.Human, AppUserId: Guid.NewGuid(), ClaimsVersion: 1);
            var ready = NewTask(requester, ImportTaskStatus.Ready);
            var expired = NewTask(requester, ImportTaskStatus.InProgress);
            expired.ProcessingLeaseId = Guid.NewGuid();
            expired.ProcessingLeaseExpiresAt = DateTime.UtcNow.AddMinutes(-2);
            var fileStorage = new LocalPayloadFileStorage(Microsoft.Extensions.Options.Options.Create(new PayloadStorageOptions { BasePath = root.FullName }));
            const string json = """{"type":"plaintext","plainText":"1399"}""";
            var ct = CancellationToken.None;
            ready.PayloadFilePath = await fileStorage.SaveAsync(ready.TaskId, json, ct);
            expired.PayloadFilePath = $"{expired.TaskId}.json";
            // 現行の EF モデルを経由せず、移行元のスキーマに存在する列で旧タスクを作成する。
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO dbo.ImportTasks
                    (TaskId, Status, PayloadFilePath, CreatedAt, UpdatedAt, ActorKind, RequestedByAppUserId,
                     RequestedClaimsVersion, ProcessingLeaseId, ProcessingLeaseExpiresAt)
                VALUES
                    ({ready.TaskId}, N'Ready', {ready.PayloadFilePath}, {ready.CreatedAt}, {ready.UpdatedAt}, N'Human',
                     {ready.RequestedByAppUserId}, {ready.RequestedClaimsVersion}, NULL, NULL),
                    ({expired.TaskId}, N'InProgress', {expired.PayloadFilePath}, {expired.CreatedAt}, {expired.UpdatedAt}, N'Human',
                     {expired.RequestedByAppUserId}, {expired.RequestedClaimsVersion}, {expired.ProcessingLeaseId}, {expired.ProcessingLeaseExpiresAt});
                """, ct);
            await db.Database.MigrateAsync();

            var command = new LegacyImportPayloadMigration(contexts, fileStorage, NullLogger<LegacyImportPayloadMigration>.Instance);
            Assert.False(await command.RunAsync(ct));
            Assert.True(File.Exists(Path.Combine(root.FullName, ready.PayloadFilePath)));
            Assert.Equal(expired.PayloadFilePath, (await db.ImportTasks.AsNoTracking().SingleAsync(t => t.TaskId == expired.TaskId)).PayloadFilePath);

            await fileStorage.SaveAsync(expired.TaskId, json, ct);
            Assert.True(await command.RunAsync(ct));
            Assert.True(await command.RunAsync(ct));
            Assert.Equal(2, await db.ImportPayloads.CountAsync(ct));
            var repository = new ImportTaskRepository(contexts);
            foreach (var task in new[] { ready, expired })
            {
                var stored = await repository.GetAsync(task.TaskId, ImportTaskAccess.ForOwner(requester), ct);
                Assert.Equal(string.Empty, stored!.PayloadFilePath);
                Assert.Equal(task.Status, stored.Status);
                Assert.Null(stored.BroadcastReceipt);
                Assert.Null(stored.BroadcastMovieCount);
                var lease = Guid.NewGuid();
                Assert.True(await repository.TryStartAsync(task.TaskId, lease, ct));
                var payload = await repository.LoadPayloadAsync(task.TaskId, lease, ct);
                Assert.Equal(json, System.Text.Encoding.UTF8.GetString(payload!));
                await repository.ReleaseLeaseAsync(task.TaskId, lease, null, false, ct);
            }
        }
        finally
        {
            root.Delete(recursive: true);
            await db.Database.EnsureDeletedAsync();
        }
    }

    /// <summary>保全中・未期限・再開対象の混在時は全件を保護し、承認済みの期限切れ入力だけを削除する。</summary>
    [RegisterSqlServerFact]
    public async Task RetentionDeletesOnlyApprovedExpiredErrorPayloads()
    {
        await using var db = CreatePayloadContexts(new CommandCapture()).CreateDbContext();
        try
        {
            await db.Database.MigrateAsync();
            var requester = new ImportTaskRequester(ImportTaskActorKind.Human, AppUserId: Guid.NewGuid(), ClaimsVersion: 1);
            var tasks = Enumerable.Range(0, 7).Select(_ => NewTask(requester, ImportTaskStatus.Error)).ToArray();
            foreach (var task in tasks)
            {
                task.CompletedAt = DateTime.UtcNow.AddDays(-31);
                db.ImportPayloads.Add(new ImportPayload { TaskId = task.TaskId, Json = [123, 125] });
            }
            tasks[2].CompletedAt = DateTime.UtcNow.AddDays(-29);
            tasks[3].Status = ImportTaskStatus.Ready;
            tasks[4].Status = ImportTaskStatus.InProgress;
            tasks[5].ProcessingLeaseId = Guid.NewGuid();
            tasks[6].PayloadFilePath = "legacy.json";
            db.ImportTasks.AddRange(tasks);
            await db.SaveChangesAsync();

            var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "expire-import-payloads.sql"));
            await db.Database.ExecuteSqlRawAsync(script);
            Assert.Equal(tasks.Length, await db.ImportPayloads.CountAsync());

            var apply = script.Replace("DECLARE @Apply bit = 0;", "DECLARE @Apply bit = 1;")
                .Replace("DECLARE @Cutoff", """
                    INSERT INTO @Approved VALUES (@first, @completed);
                    INSERT INTO @Held VALUES (@heldTaskId);
                    IF @other IS NOT NULL INSERT INTO @Approved VALUES (@other, @otherCompleted);
                    DECLARE @Cutoff
                    """);
            Task<int> RunAsync(ImportTask? other) => db.Database.ExecuteSqlRawAsync(apply,
                new SqlParameter("@first", tasks[0].TaskId),
                new SqlParameter("@completed", System.Data.SqlDbType.DateTime2) { Value = tasks[0].CompletedAt },
                new SqlParameter("@heldTaskId", tasks[1].TaskId),
                new SqlParameter("@other", System.Data.SqlDbType.UniqueIdentifier) { Value = (object?)other?.TaskId ?? DBNull.Value },
                new SqlParameter("@otherCompleted", System.Data.SqlDbType.DateTime2) { Value = (object?)other?.CompletedAt ?? DBNull.Value });

            foreach (var excluded in tasks.Skip(1))
            {
                var error = await Assert.ThrowsAsync<SqlException>(() => RunAsync(excluded));
                Assert.Equal(51011, error.Number);
                Assert.Equal(tasks.Length, await db.ImportPayloads.CountAsync());
            }

            await RunAsync(null);
            Assert.Equal(51011, (await Assert.ThrowsAsync<SqlException>(() => RunAsync(null))).Number);
            Assert.Equal(tasks.Length, await db.ImportTasks.CountAsync());
            Assert.Equal(tasks.Skip(1).Select(t => t.TaskId).Order(),
                (await db.ImportPayloads.Select(p => p.TaskId).ToListAsync()).Order());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    private static ImportTask NewTask(ImportTaskRequester requester, ImportTaskStatus status) => new()
    {
        TaskId = Guid.NewGuid(),
        ActorKind = requester.Kind,
        RequestedByAppUserId = requester.AppUserId,
        RequestedClaimsVersion = requester.ClaimsVersion,
        Status = status,
        CreatedAt = DateTime.UtcNow,
        UpdatedAt = DateTime.UtcNow
    };

    private static ContextFactory CreatePayloadContexts(CommandCapture capture)
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable(ConnectionVariable))
        {
            InitialCatalog = $"register_643_{Guid.NewGuid():N}"
        };
        var options = new DbContextOptionsBuilder<ImportTaskDbContext>()
            .UseSqlServer(connection.ConnectionString).AddInterceptors(capture).Options;
        return new ContextFactory(options);
    }

    private sealed class ContextFactory(DbContextOptions<ImportTaskDbContext> options) : IDbContextFactory<ImportTaskDbContext>
    {
        /// <inheritdoc />
        public ImportTaskDbContext CreateDbContext() => new(options);
    }

    private sealed class CommandCapture : DbCommandInterceptor
    {
        /// <summary>実行された読み取り SQL を記録します。</summary>
        public List<string> Commands { get; } = [];

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    private static ImportTaskDbContext CreateContext(string connectionString) =>
        new(new DbContextOptionsBuilder<ImportTaskDbContext>().UseSqlServer(connectionString).Options);

    private sealed class RegisterSqlServerFactAttribute : FactAttribute
    {
        /// <summary>専用 SQL Server の接続先がない場合はスキップとする。</summary>
        public RegisterSqlServerFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionVariable)))
                Skip = $"専用 SQL Server 用の {ConnectionVariable} が未設定です。";
        }
    }
}
