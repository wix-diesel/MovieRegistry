using Microsoft.Extensions.Options;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Infrastructures.Repository;

namespace MovieRegistry.Import.API.Application.Background;

/// <summary>ローカルのキューと再起動時の復旧探索を実行する。</summary>
public sealed class MovieImportBackgroundService(
    IMovieImportQueue queue, IImportTaskRepository taskRepository, ImportJobExecutor executor,
    ILogger<MovieImportBackgroundService> logger, IOptions<ImportMaintenanceOptions> maintenance,
    TimeProvider timeProvider) : BackgroundService
{
    /// <inheritdoc />
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await RestorePendingTasksAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var recoveryStop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var recovery = ImportMaintenancePolling.RunAsync(RestorePendingTasksAsync,
            ImportMaintenanceOptions.RecoveryInterval, maintenance.Value.RecoveryMaxInterval, timeProvider,
            ex => logger.LogWarning(ex, "実行権が失効したタスクの回復を再試行します。"),
            scanImmediately: false, recoveryStop.Token);
        try
        {
            await foreach (var taskId in queue.DequeueAsync(stoppingToken))
                await executor.ExecuteAsync(taskId, stoppingToken);
        }
        finally
        {
            recoveryStop.Cancel();
            try { await recovery; } catch (OperationCanceledException) when (recoveryStop.IsCancellationRequested) { }
        }
    }

    private async Task<bool> RestorePendingTasksAsync(CancellationToken cancellationToken)
    {
        var leaseCutoff = DateTime.UtcNow;
        ImportTaskScanCursor? cursor = null;
        var found = false;
        IReadOnlyList<ImportTaskRecoveryCandidate> pendingTasks;

        do
        {
            pendingTasks = await taskRepository.GetRecoveryCandidatesAsync(leaseCutoff, cursor, cancellationToken);
            if (pendingTasks.Count == 0)
                break;

            found = true;
            foreach (var task in pendingTasks)
            {
                queue.Enqueue(task.TaskId);
                logger.LogInformation("タスク {TaskId}（ステータス: {Status}）をキューに再投入しました。", task.TaskId, task.Status);
            }

            var last = pendingTasks[^1];
            cursor = new ImportTaskScanCursor(last.CreatedAt, last.TaskId);
        } while (pendingTasks.Count == ImportTaskScanCursor.PageSize);

        return found;
    }

}
