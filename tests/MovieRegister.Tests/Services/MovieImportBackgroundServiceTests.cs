using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using DotNext;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.Background;
using MovieRegistry.Import.API.Application.DTOs;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures.Repository;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Services;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace MovieRegister.Tests.Services;

/// <summary>保存済みジョブを復元しても選択した作品種別を引き継ぐことを検証します。</summary>
public class MovieImportBackgroundServiceTests
{
    /// <summary>種別指定のある新規ジョブと、種別指定のない既存ジョブを処理します。</summary>
    [Theory]
    [InlineData("csv", ExternalContentType.Movie)]
    [InlineData("csv", ExternalContentType.Tv)]
    [InlineData("csv", null)]
    [InlineData("plaintext", ExternalContentType.Movie)]
    [InlineData("plaintext", ExternalContentType.Tv)]
    [InlineData("plaintext", null)]
    public async Task RestoredTaskUsesSavedContentType(string type, ExternalContentType? contentType)
    {
        var task = new ImportTask
        {
            TaskId = Guid.NewGuid(), Status = ImportTaskStatus.Ready, PayloadFilePath = "task.json",
            ActorKind = ImportTaskActorKind.Human, RequestedByAppUserId = Guid.NewGuid(), RequestedClaimsVersion = 1
        };
        var payload = new Dictionary<string, object?>
        {
            ["type"] = type, ["provider"] = "Tmdb", ["duplicateMode"] = "Update",
            ["csvText"] = "TMDB ID\n1399", ["plainText"] = "1399",
        };
        if (contentType.HasValue) payload["contentType"] = contentType.Value.ToString();
        var repository = new Mock<IImportTaskRepository>();
        repository.Setup(r => r.GetRecoveryCandidatesAsync(It.IsAny<DateTime>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new(task.TaskId, task.Status, task.CreatedAt)]);
        repository.Setup(r => r.GetAsync(task.TaskId, It.IsAny<CancellationToken>())).ReturnsAsync(task);
        repository.Setup(r => r.TryStartAsync(task.TaskId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid leaseId, CancellationToken _) =>
            {
                task.Status = ImportTaskStatus.InProgress;
                task.ProcessingLeaseId = leaseId;
                task.ProcessingLeaseExpiresAt = DateTime.UtcNow.AddMinutes(1);
                return true;
            });
        repository.Setup(r => r.CompleteProcessingAsync(task, It.IsAny<Guid>(), false, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var queue = new Mock<IMovieImportQueue>();
        queue.Setup(q => q.DequeueAsync(It.IsAny<CancellationToken>())).Returns(ReadTask(task.TaskId));
        var storage = new Mock<IPayloadFileStorage>();
        storage.Setup(s => s.LoadAsync(task.PayloadFilePath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(JsonSerializer.Serialize(payload));
        storage.Setup(s => s.DeleteAsync(task.PayloadFilePath, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        var importer = new Mock<IMovieImportApplicationService>();
        var result = Result.FromValue(new ImportResult(1, 0, 0, []));
        importer.Setup(s => s.ImportFromCsvTextAsync("TMDB ID\n1399", ExternalProvider.Tmdb,
            DuplicateHandlingMode.Update, It.IsAny<CancellationToken>(), contentType)).ReturnsAsync(result);
        importer.Setup(s => s.ImportFromPlainTextAsync("1399", ExternalProvider.Tmdb,
            DuplicateHandlingMode.Update, It.IsAny<CancellationToken>(), contentType)).ReturnsAsync(result);
        using var services = new ServiceCollection().AddSingleton(importer.Object).WithImportAuthorization(repository.Object).BuildServiceProvider();
        using var service = ImportExecutionFixture.CreateWorker(queue.Object, repository.Object, services.GetRequiredService<IServiceScopeFactory>(),
            storage.Object,
            new ImportPayloadCleanupService(repository.Object, storage.Object, NullLogger<ImportPayloadCleanupService>.Instance));

        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10), CancellationToken.None);
        await service.StopAsync(CancellationToken.None);

        queue.Verify(q => q.Enqueue(task.TaskId), Times.Once);
        task.Status.Should().Be(ImportTaskStatus.Completed);
        task.SuccessCount.Should().Be(1);
        if (type == "csv")
            importer.Verify(s => s.ImportFromCsvTextAsync("TMDB ID\n1399", ExternalProvider.Tmdb,
                DuplicateHandlingMode.Update, It.IsAny<CancellationToken>(), contentType), Times.Once);
        else
            importer.Verify(s => s.ImportFromPlainTextAsync("1399", ExternalProvider.Tmdb,
                DuplicateHandlingMode.Update, It.IsAny<CancellationToken>(), contentType), Times.Once);
    }

    /// <summary>復旧の待機中にも、新規通知の処理と30秒ごとの実行権更新が独立して進みます。</summary>
    [Fact]
    public async Task QueueAndLeaseRenewalContinueDuringRecoveryBackoff()
    {
        var clock = new ImportMaintenanceTestClock();
        var queue = new MovieImportQueue();
        var repository = new Mock<IImportTaskRepository>();
        var task = new ImportTask
        {
            TaskId = Guid.NewGuid(), PayloadFilePath = "task.json", Status = ImportTaskStatus.Ready,
            ActorKind = ImportTaskActorKind.Human, RequestedByAppUserId = Guid.NewGuid(), RequestedClaimsVersion = 1
        };
        repository.Setup(r => r.GetRecoveryCandidatesAsync(It.IsAny<DateTime>(), null, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        repository.Setup(r => r.GetAsync(task.TaskId, It.IsAny<CancellationToken>())).ReturnsAsync(task);
        repository.Setup(r => r.TryStartAsync(task.TaskId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid leaseId, CancellationToken _) =>
            {
                task.Status = ImportTaskStatus.InProgress;
                task.ProcessingLeaseId = leaseId;
                task.ProcessingLeaseExpiresAt = DateTime.UtcNow.AddMinutes(2);
                return true;
            });
        using var renewed = new SemaphoreSlim(0);
        repository.Setup(r => r.RenewLeaseAsync(task.TaskId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Callback(() => renewed.Release()).ReturnsAsync(true);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var importer = new Mock<IMovieImportApplicationService>();
        importer.Setup(s => s.ImportFromJsonAsync(It.IsAny<IEnumerable<MovieImportDto>>(), DuplicateHandlingMode.Update,
                It.IsAny<CancellationToken>()))
            .Returns(async (IEnumerable<MovieImportDto> _, DuplicateHandlingMode _, CancellationToken token) =>
            {
                started.SetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return Result.FromValue(new ImportResult(1, 0, 0, []));
            });
        var storage = new Mock<IPayloadFileStorage>();
        storage.Setup(s => s.LoadAsync(task.PayloadFilePath, It.IsAny<CancellationToken>()))
            .ReturnsAsync("""{"type":"json","duplicateMode":"Update","movies":[]}""");
        using var services = new ServiceCollection().AddSingleton(importer.Object).WithImportAuthorization(repository.Object).BuildServiceProvider();
        using var cleanup = new ImportPayloadCleanupService(repository.Object, storage.Object, NullLogger<ImportPayloadCleanupService>.Instance);
        using var service = ImportExecutionFixture.CreateWorker(queue, repository.Object, services.GetRequiredService<IServiceScopeFactory>(),
            storage.Object, cleanup,
            OptionsFactory.Create(new ImportMaintenanceOptions { RecoveryMaxInterval = TimeSpan.FromSeconds(70) }), clock);

        await service.StartAsync(CancellationToken.None);
        try
        {
            (await clock.NextTimerAsync()).Tick();
            (await clock.NextTimerAsync()).Tick();
            var recovery = await clock.NextTimerAsync();
            Assert.Equal(TimeSpan.FromSeconds(70), recovery.DueTime);

            queue.Enqueue(task.TaskId);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var lease = await clock.NextTimerAsync();
            Assert.Equal(TimeSpan.FromSeconds(30), lease.DueTime);
            Assert.Equal(TimeSpan.FromSeconds(30), lease.Period);
            for (var i = 0; i < 2; i++)
            {
                lease.Tick();
                Assert.True(await renewed.WaitAsync(TimeSpan.FromSeconds(10)));
            }

            repository.Verify(r => r.RenewLeaseAsync(task.TaskId, task.ProcessingLeaseId!.Value,
                It.IsAny<CancellationToken>()), Times.Exactly(2));
            repository.Verify(r => r.GetRecoveryCandidatesAsync(It.IsAny<DateTime>(), null, It.IsAny<CancellationToken>()), Times.Exactly(3));
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    private static async IAsyncEnumerable<Guid> ReadTask(Guid taskId)
    {
        await Task.Yield();
        yield return taskId;
    }
}

