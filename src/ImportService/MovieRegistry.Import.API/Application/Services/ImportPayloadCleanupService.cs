using DotNext;
using Microsoft.Extensions.Options;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.Background;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures.Repository;

namespace MovieRegistry.Import.API.Application.Services;

/// <summary>キャンセルされたタスクのペイロードを削除し、失敗した削除を定期的に再試行します。</summary>
public sealed class ImportPayloadCleanupService : BackgroundService
{
    private readonly IImportTaskRepository _repository;
    private readonly IPayloadFileStorage _storage;
    private readonly ILogger<ImportPayloadCleanupService> _logger;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _cleanupMaxInterval;

    /// <summary>ペイロードの削除と再試行に必要な依存関係を受け取ります。</summary>
    public ImportPayloadCleanupService(IImportTaskRepository repository, IPayloadFileStorage storage,
        ILogger<ImportPayloadCleanupService> logger, IOptions<ImportMaintenanceOptions>? maintenance = null,
        TimeProvider? timeProvider = null)
    {
        _repository = repository;
        _storage = storage;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _cleanupMaxInterval = (maintenance?.Value ?? new ImportMaintenanceOptions()).CleanupMaxInterval;
    }

    /// <summary>キャンセル済みのペイロードを冪等に削除し、削除成功をDBへ記録します。</summary>
    public async Task CleanupAsync(ImportTask task, CancellationToken cancellationToken)
    {
        if (task.Status != ImportTaskStatus.Canceled || string.IsNullOrWhiteSpace(task.PayloadFilePath)) return;
        var path = task.PayloadFilePath;
        try
        {
            await _storage.DeleteAsync(path, cancellationToken).ConfigureAwait(false);
            if (await _repository.ClearCanceledPayloadAsync(task.TaskId, path, cancellationToken).ConfigureAwait(false))
                task.PayloadFilePath = string.Empty;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            task.PayloadFilePath = path;
            _logger.LogWarning(ex, "キャンセル済みタスクのペイロード削除を再試行します。TaskId={TaskId}", task.TaskId);
        }
    }

    /// <summary>過去のキャンセルや削除失敗で残った旧ファイルを、最大100件ずつ回収します。</summary>
    /// <returns>対象の有無、または探索に失敗した場合はそのエラー。</returns>
    public async Task<Result<bool>> SweepAsync(CancellationToken cancellationToken)
    {
        try
        {
            ImportTaskScanCursor? cursor = null;
            var found = false;
            IReadOnlyList<ImportTask> tasks;
            do
            {
                tasks = await _repository.GetCanceledWithPayloadAsync(cursor, cancellationToken).ConfigureAwait(false);
                if (tasks.Count == 0)
                    break;

                found = true;
                foreach (var task in tasks)
                    await CleanupAsync(task, cancellationToken).ConfigureAwait(false);

                var last = tasks[^1];
                cursor = new ImportTaskScanCursor(last.CreatedAt, last.TaskId);
            } while (tasks.Count == ImportTaskScanCursor.PageSize);

            return Result.FromValue(found);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result.FromException<bool>(ex);
        }
    }

    /// <inheritdoc />
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => ImportMaintenancePolling.RunAsync(
        async cancellationToken => (await SweepAsync(cancellationToken).ConfigureAwait(false)).Value,
        ImportMaintenanceOptions.CleanupInterval, _cleanupMaxInterval, _timeProvider,
        ex => _logger.LogWarning(ex, "キャンセル済みペイロードの定期回収を次回再試行します。"),
        scanImmediately: true, stoppingToken);
}

