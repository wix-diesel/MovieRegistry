using System.Data.Common;
using Microsoft.Extensions.DependencyInjection;
using DotNext;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MovieRegistry.Import.API.Application.Background;
using MovieRegistry.Import.API.Application.DTOs;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.Mappers;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Controllers;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures;
using MovieRegistry.Import.API.Infrastructures.Repository;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Services;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace MovieRegister.Tests.Services;

/// <summary>実DB・実ファイルでキャンセル後の清掃と処理開始との競合を検証します。</summary>
public sealed class ImportPayloadCleanupSecurityTests : IDisposable
{
    private static readonly ImportTaskRequester Requester = new(ImportTaskActorKind.Human, AppUserId: Guid.NewGuid(), ClaimsVersion: 1);
    private static readonly ImportTaskAccess Owner = ImportTaskAccess.ForOwner(Requester);
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly string _root = Path.Combine(Path.GetTempPath(), "import-cleanup-security-" + Guid.NewGuid());
    private readonly ImportTaskRepository _repository;
    private readonly LocalPayloadFileStorage _storage;
    private readonly MovieImportQueue _queue = new();
    private readonly ImportPayloadCleanupService _cleanup;
    private readonly ContextFactory _contexts;
    private readonly SelectCounter _selects = new();

    /// <summary>外部サービスを使わないDBとストレージを用意します。</summary>
    public ImportPayloadCleanupSecurityTests()
    {
        _connection.Open();
        var options = new DbContextOptionsBuilder<ImportTaskDbContext>().UseSqlite(_connection).AddInterceptors(_selects).Options;
        using var context = new ImportTaskDbContext(options);
        context.Database.EnsureCreated();
        _contexts = new ContextFactory(options);
        _repository = new ImportTaskRepository(_contexts);
        _storage = new LocalPayloadFileStorage(OptionsFactory.Create(new PayloadStorageOptions { BasePath = _root }));
        _cleanup = new ImportPayloadCleanupService(_repository, _storage, NullLogger<ImportPayloadCleanupService>.Instance);
    }

    /// <summary>キャンセル直後にファイルとDBの保存先参照を削除します。</summary>
    [Fact]
    public async Task CancelRemovesPayloadBeforeQueueSkipsTask()
    {
        var task = await EnqueueAsync();
        var path = Path.Combine(_root, task.PayloadFilePath);
        Assert.True(File.Exists(path));
        Assert.IsType<NoContentResult>(await Controller(_cleanup).CancelTaskAsync(task.TaskId, CancellationToken.None));
        Assert.False(File.Exists(path));
        var stored = await _repository.GetAsync(task.TaskId, CancellationToken.None);
        Assert.Equal(ImportTaskStatus.Canceled, stored!.Status);
        Assert.Equal(string.Empty, stored.PayloadFilePath);
        Assert.False(await _repository.TryStartAsync(task.TaskId, Guid.NewGuid(), CancellationToken.None));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await using var entries = _queue.DequeueAsync(cancellation.Token).GetAsyncEnumerator();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await entries.MoveNextAsync());
    }

    /// <summary>削除失敗後もキャンセルを保持し、後の回収でファイルを削除します。</summary>
    [Fact]
    public async Task FailedDeleteIsRetriedBySweep()
    {
        var task = await EnqueueAsync();
        var path = Path.Combine(_root, task.PayloadFilePath);
        var failingStorage = new Mock<IPayloadFileStorage>();
        failingStorage.Setup(s => s.DeleteAsync(task.PayloadFilePath, It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("テスト用の一時的な削除失敗"));
        using var failingCleanup = new ImportPayloadCleanupService(_repository, failingStorage.Object, NullLogger<ImportPayloadCleanupService>.Instance);
        Assert.IsType<NoContentResult>(await Controller(failingCleanup).CancelTaskAsync(task.TaskId, CancellationToken.None));
        var pending = await _repository.GetAsync(task.TaskId, CancellationToken.None);
        Assert.Equal(ImportTaskStatus.Canceled, pending!.Status);
        Assert.False(string.IsNullOrEmpty(pending.PayloadFilePath));
        Assert.True(File.Exists(path));
        await _cleanup.SweepAsync(CancellationToken.None);
        Assert.False(File.Exists(path));
        Assert.Equal(string.Empty, (await _repository.GetAsync(task.TaskId, CancellationToken.None))!.PayloadFilePath);
    }

    /// <summary>以前のバージョンでキャンセル済みのファイルも、冪等に回収します。</summary>
    [Fact]
    public async Task SweepRecoversPreviouslyCanceledPayloads()
    {
        var task = await EnqueueAsync();
        var path = Path.Combine(_root, task.PayloadFilePath);
        Assert.True(await _repository.TryCancelAsync(task.TaskId, Owner, CancellationToken.None));
        Assert.True((await _cleanup.SweepAsync(CancellationToken.None)).Value);
        Assert.False((await _cleanup.SweepAsync(CancellationToken.None)).Value);
        Assert.False(File.Exists(path));
        Assert.Empty(await _repository.GetCanceledWithPayloadAsync(null, CancellationToken.None));
    }

    /// <summary>照会失敗を結果のエラーとして返し、定期探索では初期間隔に戻して再試行します。</summary>
    [Fact]
    public async Task SweepQueryFailureReturnsErrorAndResetsPollingInterval()
    {
        var failure = new InvalidOperationException("テスト用の一時的な照会失敗");
        var repository = new Mock<IImportTaskRepository>(MockBehavior.Strict);
        repository.SetupSequence(r => r.GetCanceledWithPayloadAsync(null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(failure).ReturnsAsync([]).ReturnsAsync([]).ThrowsAsync(failure);
        var clock = new ImportMaintenanceTestClock();
        using var service = new ImportPayloadCleanupService(repository.Object, _storage,
            NullLogger<ImportPayloadCleanupService>.Instance, timeProvider: clock);

        var result = await service.SweepAsync(CancellationToken.None);
        Assert.False(result.IsSuccessful);
        Assert.Same(failure, result.Error);

        await service.StartAsync(CancellationToken.None);
        try
        {
            (await clock.NextTimerAsync()).Tick();
            var backedOff = await clock.NextTimerAsync();
            Assert.Equal(TimeSpan.FromMinutes(2), backedOff.DueTime);

            backedOff.Tick();
            var retry = await clock.NextTimerAsync();
            Assert.Equal(TimeSpan.FromMinutes(1), retry.DueTime);
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>起動照会を含む待機1時間の SQL 回数を、従来の固定間隔での照会回数と比較します。</summary>
    [Theory]
    [InlineData(true, 120, 15)]
    [InlineData(false, 60, 14)]
    public async Task IdleHourReducesDatabaseQueries(bool recovery, int previousQueries, int expectedQueries)
    {
        var clock = new ImportMaintenanceTestClock();
        var options = OptionsFactory.Create(new ImportMaintenanceOptions());
        using var services = new ServiceCollection().BuildServiceProvider();
        using var cleanup = new ImportPayloadCleanupService(_repository, _storage, NullLogger<ImportPayloadCleanupService>.Instance, options, clock);
        using var worker = new MovieImportBackgroundService(_queue, _repository, services.GetRequiredService<IServiceScopeFactory>(),
            _storage, NullLogger<MovieImportBackgroundService>.Instance, cleanup, options, clock);
        var service = recovery ? (Microsoft.Extensions.Hosting.BackgroundService)worker : cleanup;
        var selectsBefore = _selects.Count;
        await service.StartAsync(CancellationToken.None);
        try
        {
            var timer = await clock.NextTimerAsync();
            Assert.Equal(TimeSpan.FromSeconds(recovery ? 30 : 60), timer.DueTime);
            var elapsed = timer.DueTime;
            while (elapsed < TimeSpan.FromHours(1))
            {
                timer.Tick();
                timer = await clock.NextTimerAsync();
                Assert.InRange(timer.DueTime, TimeSpan.FromSeconds(recovery ? 30 : 60), TimeSpan.FromMinutes(5));
                elapsed += timer.DueTime;
            }

            Assert.Equal(TimeSpan.FromMinutes(5), timer.DueTime);
            Assert.Equal(expectedQueries, _selects.Count - selectsBefore);
            Assert.Equal(previousQueries, TimeSpan.FromHours(1) / TimeSpan.FromSeconds(recovery ? 30 : 60));
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>待機上限に達した後も、削除に失敗した旧ファイルを次回に再試行し、後続行の清掃を進めます。</summary>
    [Fact]
    public async Task CleanupRetriesFailedFileAtCapAndPassesFailedPage()
    {
        var clock = new ImportMaintenanceTestClock();
        var storage = new Mock<IPayloadFileStorage>();
        storage.Setup(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        storage.SetupSequence(s => s.DeleteAsync("retry.json", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("テスト用の一時的な削除失敗")).Returns(Task.CompletedTask);
        using var service = new ImportPayloadCleanupService(_repository, storage.Object,
            NullLogger<ImportPayloadCleanupService>.Instance,
            OptionsFactory.Create(new ImportMaintenanceOptions { CleanupMaxInterval = TimeSpan.FromSeconds(75) }), clock);

        await service.StartAsync(CancellationToken.None);
        try
        {
            (await clock.NextTimerAsync()).Tick();
            var atCap = await clock.NextTimerAsync();
            Assert.Equal(TimeSpan.FromSeconds(75), atCap.DueTime);
            var created = DateTime.UtcNow;
            var retry = new ImportTask
            {
                TaskId = Guid.NewGuid(), CreatedAt = created.AddSeconds(-1),
                Status = ImportTaskStatus.Canceled, PayloadFilePath = "retry.json"
            };
            await using var db = _contexts.CreateDbContext();
            db.ImportTasks.Add(retry);
            db.ImportTasks.AddRange(Enumerable.Range(0, 104).Select(i => new ImportTask
            {
                TaskId = Guid.NewGuid(), CreatedAt = created, Status = ImportTaskStatus.Canceled, PayloadFilePath = $"{i}.json"
            }));
            await db.SaveChangesAsync();

            atCap.Tick();
            var retryTimer = await clock.NextTimerAsync();
            Assert.Equal(TimeSpan.FromMinutes(1), retryTimer.DueTime);
            var pending = Assert.Single(await _repository.GetCanceledWithPayloadAsync(null, CancellationToken.None));
            Assert.Equal(retry.TaskId, pending.TaskId);
            storage.Verify(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(105));

            retryTimer.Tick();
            await clock.NextTimerAsync();
            Assert.Empty(await _repository.GetCanceledWithPayloadAsync(null, CancellationToken.None));
            storage.Verify(s => s.DeleteAsync("retry.json", It.IsAny<CancellationToken>()), Times.Exactly(2));
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>起動前と待機中に失効した実行権を、それぞれ起動時と次の上限内の照会で復旧します。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExpiredTaskIsDispatchedAtStartupOrNextCappedScan(bool alreadyExpired)
    {
        var clock = new ImportMaintenanceTestClock();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var importer = new Mock<IMovieImportApplicationService>();
        importer.Setup(s => s.ImportFromJsonAsync(It.IsAny<IEnumerable<MovieImportDto>>(), DuplicateHandlingMode.Skip,
            It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            started.SetResult();
            return Result.FromValue(new ImportResult(1, 0, 0, []));
        });
        using var services = new ServiceCollection().AddSingleton(importer.Object).WithImportAuthorization(_repository).BuildServiceProvider();
        var task = await EnqueueAsync(notify: false);
        Assert.True(await _repository.TryStartAsync(task.TaskId, Guid.NewGuid(), CancellationToken.None));
        task = (await _repository.GetAsync(task.TaskId, CancellationToken.None))!;
        if (alreadyExpired)
            await ExpireAsync();

        using var service = new MovieImportBackgroundService(_queue, _repository, services.GetRequiredService<IServiceScopeFactory>(),
            _storage, NullLogger<MovieImportBackgroundService>.Instance, _cleanup,
            OptionsFactory.Create(new ImportMaintenanceOptions { RecoveryMaxInterval = TimeSpan.FromSeconds(45) }), clock);
        await service.StartAsync(CancellationToken.None);
        try
        {
            if (!alreadyExpired)
            {
                (await clock.NextTimerAsync()).Tick();
                var atCap = await clock.NextTimerAsync();
                Assert.Equal(TimeSpan.FromSeconds(45), atCap.DueTime);
                Assert.False(started.Task.IsCompleted);
                await ExpireAsync();
                atCap.Tick();
            }

            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }

        async Task ExpireAsync()
        {
            task.ProcessingLeaseExpiresAt = DateTime.UtcNow.AddSeconds(-1);
            await _repository.UpdateAsync(task, CancellationToken.None);
        }
    }

    /// <summary>処理開始が先に成功した場合はキャンセルせず、実行中ファイルも削除しません。</summary>
    [Fact]
    public async Task StartedTaskCannotBeCanceledOrCleaned()
    {
        var task = await EnqueueAsync();
        var path = Path.Combine(_root, task.PayloadFilePath);
        Assert.True(await _repository.TryStartAsync(task.TaskId, Guid.NewGuid(), CancellationToken.None));
        Assert.IsType<ConflictObjectResult>(await Controller(_cleanup).CancelTaskAsync(task.TaskId, CancellationToken.None));
        await _cleanup.SweepAsync(CancellationToken.None);
        Assert.True(File.Exists(path));
        Assert.Equal(ImportTaskStatus.InProgress, (await _repository.GetAsync(task.TaskId, CancellationToken.None))!.Status);
    }

    /// <summary>有効な実行権の二重取得を拒否し、期限切れだけを別ワーカーが回復できます。</summary>
    [Fact]
    public async Task ClaimIsExclusiveAndExpiredOwnerCannotCommit()
    {
        var task = await EnqueueAsync();
        var firstLease = Guid.NewGuid();
        var nextLease = Guid.NewGuid();
        Assert.True(await _repository.TryStartAsync(task.TaskId, firstLease, CancellationToken.None));
        Assert.False(await _repository.TryStartAsync(task.TaskId, nextLease, CancellationToken.None));
        Assert.Empty(await _repository.GetRecoveryCandidatesAsync(DateTime.UtcNow, null, CancellationToken.None));
        Assert.True(await _repository.RenewLeaseAsync(task.TaskId, firstLease, CancellationToken.None));
        var expired = (await _repository.GetAsync(task.TaskId, CancellationToken.None))!;
        var startedAt = expired.StartedAt;
        expired.ProcessingLeaseExpiresAt = DateTime.UtcNow.AddSeconds(-1);
        await _repository.UpdateAsync(expired, CancellationToken.None);
        Assert.Single(await _repository.GetRecoveryCandidatesAsync(DateTime.UtcNow, null, CancellationToken.None));
        Assert.True(await _repository.TryStartAsync(task.TaskId, nextLease, CancellationToken.None));
        Assert.False(await _repository.RenewLeaseAsync(task.TaskId, firstLease, CancellationToken.None));
        expired.Status = ImportTaskStatus.Completed;
        Assert.False(await _repository.CompleteProcessingAsync(expired, firstLease, false, CancellationToken.None));
        var current = (await _repository.GetAsync(task.TaskId, CancellationToken.None))!;
        Assert.Equal(startedAt, current.StartedAt);
        Assert.Equal(nextLease, current.ProcessingLeaseId);
        current.Status = ImportTaskStatus.Completed;
        Assert.True(await _repository.CompleteProcessingAsync(current, nextLease, false, CancellationToken.None));
        Assert.False(await _repository.TryStartAsync(task.TaskId, Guid.NewGuid(), CancellationToken.None));
    }

    /// <summary>古い読取り結果から清掃しても、最新の結果や日時を巻き戻しません。</summary>
    [Fact]
    public async Task CleanupOnlyUpdatesMatchingCanceledPayload()
    {
        var stale = await EnqueueAsync();
        Assert.True(await _repository.TryCancelAsync(stale.TaskId, Owner, CancellationToken.None));
        var latest = (await _repository.GetAsync(stale.TaskId, CancellationToken.None))!;
        latest.Results = "最新の結果";
        latest.SuccessCount = 7;
        latest.UpdatedAt = DateTime.UtcNow.AddMinutes(1);
        await _repository.UpdateAsync(latest, CancellationToken.None);
        stale.Status = ImportTaskStatus.Canceled;
        await _cleanup.CleanupAsync(stale, CancellationToken.None);
        var stored = (await _repository.GetAsync(stale.TaskId, CancellationToken.None))!;
        Assert.Equal(string.Empty, stored.PayloadFilePath);
        Assert.Equal(latest.UpdatedAt, stored.UpdatedAt);
        Assert.Equal("最新の結果", stored.Results);
        Assert.Equal(7, stored.SuccessCount);
        Assert.False(await _repository.ClearCanceledPayloadAsync(stale.TaskId, "別のファイル.json", CancellationToken.None));
    }

    /// <summary>同じタスクを2つの実ワーカーが受け取っても、取込みとファイル削除は1回だけです。</summary>
    [Fact]
    public async Task DuplicateWorkersDoNotImportOrDeleteActivePayload()
    {
        var task = await EnqueueAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var importer = new Mock<IMovieImportApplicationService>();
        importer.Setup(s => s.ImportFromJsonAsync(It.IsAny<IEnumerable<MovieImportDto>>(), DuplicateHandlingMode.Skip, It.IsAny<CancellationToken>()))
            .Returns(async (IEnumerable<MovieImportDto> _, DuplicateHandlingMode _, CancellationToken token) =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
                return Result.FromValue(new ImportResult(1, 0, 0, []));
            });
        using var services = new ServiceCollection().AddSingleton(importer.Object).WithImportAuthorization(_repository).BuildServiceProvider();
        MovieImportBackgroundService Worker()
        {
            var queue = new Mock<IMovieImportQueue>();
            queue.Setup(q => q.DequeueAsync(It.IsAny<CancellationToken>())).Returns(ReadTask(task.TaskId));
            return new MovieImportBackgroundService(queue.Object, _repository, services.GetRequiredService<IServiceScopeFactory>(),
                _storage,
                NullLogger<MovieImportBackgroundService>.Instance, _cleanup);
        }
        using var first = Worker();
        using var second = Worker();
        try
        {
            await first.StartAsync(CancellationToken.None);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await second.StartAsync(CancellationToken.None);
            await second.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(File.Exists(Path.Combine(_root, task.PayloadFilePath)));
            Assert.Equal(ImportTaskStatus.InProgress, (await _repository.GetAsync(task.TaskId, CancellationToken.None))!.Status);
            release.TrySetResult();
            await first.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(File.Exists(Path.Combine(_root, task.PayloadFilePath)));
            Assert.Equal(ImportTaskStatus.Completed, (await _repository.GetAsync(task.TaskId, CancellationToken.None))!.Status);
            importer.Verify(s => s.ImportFromJsonAsync(It.IsAny<IEnumerable<MovieImportDto>>(), DuplicateHandlingMode.Skip, It.IsAny<CancellationToken>()), Times.Once);
        }
        finally
        {
            release.TrySetResult();
            await first.StopAsync(CancellationToken.None);
            await second.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>SQL Server用のモデル差分と実行権列のDDLを、外部DB接続なしで検証します。</summary>
    [Fact]
    public void LeaseMigrationMatchesSqlServerModel()
    {
        var options = new DbContextOptionsBuilder<ImportTaskDbContext>()
            .UseSqlServer("Server=localhost;Database=MigrationValidation;Integrated Security=true;TrustServerCertificate=true").Options;
        using var context = new ImportTaskDbContext(options);
        Assert.False(context.Database.HasPendingModelChanges());
        var script = context.GetService<IMigrator>().GenerateScript(toMigration: "20261108000000_AddImportProcessingLeases");
        Assert.Contains("ALTER TABLE [ImportTasks] ADD [ProcessingLeaseId] uniqueidentifier NULL", script);
        Assert.Contains("ALTER TABLE [ImportTasks] ADD [ProcessingLeaseExpiresAt] datetime2 NULL", script);
    }

    private static async IAsyncEnumerable<Guid> ReadTask(Guid taskId)
    {
        await Task.Yield();
        yield return taskId;
    }

    private ImportTasksController Controller(ImportPayloadCleanupService cleanup) => new(_repository, _queue, new ImportTaskMapper(),
        NullLogger<ImportTasksController>.Instance, cleanup)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
            {
                User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                    [new("claims_version", "1"), new("app_user_id", Requester.AppUserId!.Value.ToString())], Microsoft.Extensions.Hosting.FirebaseHumanDefaults.AuthenticationScheme))
            }
        }
    };

    private async Task<ImportTask> EnqueueAsync(bool notify = true)
    {
        var id = Guid.NewGuid();
        var path = await _storage.SaveAsync(id, """{"type":"json","movies":[{"title":"テスト用"}]}""", CancellationToken.None);
        var task = new ImportTask
        {
            TaskId = id,
            Status = ImportTaskStatus.Ready,
            ActorKind = Requester.Kind,
            RequestedByAppUserId = Requester.AppUserId,
            RequestedClaimsVersion = Requester.ClaimsVersion,
            PayloadFilePath = path,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        await using var context = _contexts.CreateDbContext();
        context.ImportTasks.Add(task);
        await context.SaveChangesAsync();
        if (notify)
            _queue.Enqueue(id);
        return task;
    }

    /// <summary>テスト用ファイルとDBを破棄します。</summary>
    public void Dispose()
    {
        _cleanup.Dispose();
        _connection.Dispose();
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private sealed class ContextFactory(DbContextOptions<ImportTaskDbContext> options) : IDbContextFactory<ImportTaskDbContext>
    {
        /// <inheritdoc />
        public ImportTaskDbContext CreateDbContext() => new(options);
    }

    private sealed class SelectCounter : DbCommandInterceptor
    {
        private int _count;
        internal int Count => Volatile.Read(ref _count);

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("SELECT", StringComparison.Ordinal))
                Interlocked.Increment(ref _count);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}

