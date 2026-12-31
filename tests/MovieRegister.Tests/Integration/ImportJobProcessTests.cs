using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MovieCollector.Shared.Enums;
using MovieRegister.Services;
using MovieRegister.Tests.Services;
using MovieRegistry.Import.API.Application.Background;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures;
using MovieRegistry.Import.API.Infrastructures.Repository;

namespace MovieRegister.Tests.Integration;

/// <summary>別プロセスの強制停止後も既存のチェックポイントから再開できることを検証する。</summary>
public sealed class ImportJobProcessTests
{
    private const string ChildDatabase = "MOVIEREGISTRY_IMPORT_PROCESS_TEST_DB";
    private const string ChildTask = "MOVIEREGISTRY_IMPORT_PROCESS_TEST_TASK";
    private static readonly CancellationToken Ct = CancellationToken.None;
    private const int ItemCount = 320;
    private const int BeforeStop = 20;

    /// <summary>OS がワーカーを終了させても、確定した20件を引き継いで残りを処理する。</summary>
    [Fact]
    public async Task ProcessKillResumesRemainingItemsAndPreservesCounts()
    {
        var directory = Directory.CreateTempSubdirectory();
        var database = Path.Combine(directory.FullName, "import.db");
        var contexts = new ContextFactory(database);
        var repository = new ImportTaskRepository(contexts);
        var taskId = Guid.NewGuid();
        try
        {
            await using (var setup = contexts.CreateDbContext())
                await setup.Database.EnsureCreatedAsync(Ct);

            var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
            {
                type = "plaintext",
                provider = "Tmdb",
                plainText = string.Join(',', Enumerable.Range(1, ItemCount))
            });
            await repository.CreateAsync(new ImportTask
            {
                TaskId = taskId, Status = ImportTaskStatus.Ready, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
                ActorKind = ImportTaskActorKind.Human, RequestedByAppUserId = Guid.NewGuid(), RequestedClaimsVersion = 1
            }, payload, Ct);

            using var child = StartWorker(database, taskId);
            var stdout = child.StandardOutput.ReadToEndAsync(Ct);
            var stderr = child.StandardError.ReadToEndAsync(Ct);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                while (!child.HasExited)
                {
                    var task = await repository.GetAsync(taskId, timeout.Token);
                    if (task?.ProcessedCount == BeforeStop)
                        break;
                    await Task.Delay(50, timeout.Token);
                }

                Assert.False(child.HasExited, child.HasExited ? await stdout + await stderr : null);
            }
            finally
            {
                if (!child.HasExited)
                    child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync(CancellationToken.None);
                await Task.WhenAll(stdout, stderr);
            }

            var interrupted = (await repository.GetAsync(taskId, Ct))!;
            Assert.Equal(BeforeStop, interrupted.ProcessedCount);
            Assert.NotNull(interrupted.ProcessingLeaseId);
            await using (var db = contexts.CreateDbContext())
                await db.ImportTasks.Where(task => task.TaskId == taskId).ExecuteUpdateAsync(
                    set => set.SetProperty(task => task.ProcessingLeaseExpiresAt, DateTime.UtcNow.AddSeconds(-1)), Ct);

            var imported = new List<int>();
            using var resumed = CreateServices(repository, (index, _) =>
            {
                imported.Add(index);
                return Task.FromResult(new RegisterMovieResult($"作品 {index}", false, index));
            });
            var result = await resumed.GetRequiredService<ImportJobExecutor>().ExecuteAsync(taskId, Ct);
            Assert.Equal(ImportJobOutcome.Completed, result);
            Assert.Equal(Enumerable.Range(BeforeStop + 1, ItemCount - BeforeStop), imported);
            var completed = (await repository.GetAsync(taskId, Ct))!;
            Assert.Equal(ItemCount, completed.SuccessCount);
            Assert.Equal(ItemCount, completed.ProcessedCount);
            Assert.Equal(0, completed.SkipCount);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    /// <summary>停止するまで別プロセス内で共通のワーカーを実行する。</summary>
    [Fact]
    public async Task ProcessWorkerFixture()
    {
        if (Environment.GetEnvironmentVariable(ChildDatabase) is not { } path ||
            !Guid.TryParse(Environment.GetEnvironmentVariable(ChildTask), out var taskId))
            return;

        var repository = new ImportTaskRepository(new ContextFactory(path));
        using var services = CreateServices(repository, async (index, ct) =>
        {
            if (index > BeforeStop)
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new RegisterMovieResult($"作品 {index}", false, index);
        });
        await services.GetRequiredService<ImportJobExecutor>().ExecuteAsync(taskId, Ct);
    }

    private static Process StartWorker(string database, Guid taskId)
    {
        var info = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add("vstest");
        info.ArgumentList.Add(typeof(ImportJobProcessTests).Assembly.Location);
        info.ArgumentList.Add($"--TestCaseFilter:FullyQualifiedName={typeof(ImportJobProcessTests).FullName}.{nameof(ProcessWorkerFixture)}");
        info.Environment[ChildDatabase] = database;
        info.Environment[ChildTask] = taskId.ToString("D");
        return Process.Start(info) ?? throw new InvalidOperationException("検証用ワーカーを起動できませんでした。");
    }

    private static ServiceProvider CreateServices(ImportTaskRepository repository, Func<int, CancellationToken, Task<RegisterMovieResult>> register)
    {
        var orchestrator = new Mock<IMovieRegistrationOrchestrator>();
        orchestrator.Setup(value => value.RegisterAsync(It.IsAny<ExternalMovieId>(), It.IsAny<CancellationToken>(),
            It.IsAny<DuplicateHandlingMode>())).Returns((ExternalMovieId movie, CancellationToken ct, DuplicateHandlingMode _) =>
                register(int.Parse(movie.ExternalId, System.Globalization.CultureInfo.InvariantCulture), ct));

        var services = new ServiceCollection().WithImportAuthorization(repository);
        services.AddHttpClient("Catalog", client => client.BaseAddress = new Uri("https://catalog.example.test"))
            .ConfigurePrimaryHttpMessageHandler(() => new NoReceiptTransport());
        services.AddScoped(provider => new ImportItemExecution(provider.GetRequiredService<ImportExecutionContext>(),
            repository, provider.GetRequiredService<IHttpClientFactory>()));
        services.AddScoped<IMovieImportApplicationService>(provider => new MovieImportApplicationService(orchestrator.Object,
            repository, NullLogger<MovieImportApplicationService>.Instance, items: provider.GetRequiredService<ImportItemExecution>()));
        var storage = Mock.Of<IPayloadFileStorage>();
        services.AddSingleton(provider => new ImportJobExecutor(repository, provider.GetRequiredService<IServiceScopeFactory>(), storage,
            new ImportPayloadCleanupService(repository, storage, NullLogger<ImportPayloadCleanupService>.Instance),
            TimeProvider.System, NullLogger<ImportJobExecutor>.Instance));
        return services.BuildServiceProvider();
    }

    private sealed class ContextFactory(string path) : IDbContextFactory<ImportTaskDbContext>
    {
        public ImportTaskDbContext CreateDbContext() => new(new DbContextOptionsBuilder<ImportTaskDbContext>()
            .UseSqlite($"Data Source={path};Pooling=False").Options);
    }

    private sealed class NoReceiptTransport : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
    }
}
