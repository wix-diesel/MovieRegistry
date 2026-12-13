using System.Text.Json;
using System.Text.Json.Serialization;
using DotNext;
using Microsoft.Extensions.Options;
using MovieCollector.Shared.Authorization;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.DTOs;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures.Repository;

namespace MovieRegistry.Import.API.Application.Background;

/// <summary>
/// 映画インポートタスクをバックグラウンドで処理するホステッド サービス。
/// </summary>
public class MovieImportBackgroundService : BackgroundService
{
    private static readonly JsonSerializerOptions PayloadJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IMovieImportQueue _queue;
    private readonly IImportTaskRepository _taskRepository;
    private readonly IServiceScopeFactory _scopes;
    private readonly IPayloadFileStorage _payloadFileStorage;
    private readonly ILogger<MovieImportBackgroundService> _logger;
    private readonly ImportPayloadCleanupService _payloadCleanup;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _recoveryMaxInterval;
    private static readonly TimeSpan LeaseRenewalInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// <see cref="MovieImportBackgroundService"/> の新しいインスタンスを生成する。
    /// </summary>
    public MovieImportBackgroundService(
        IMovieImportQueue queue,
        IImportTaskRepository taskRepository,
        IServiceScopeFactory scopes,
        IPayloadFileStorage payloadFileStorage,
        ILogger<MovieImportBackgroundService> logger,
        ImportPayloadCleanupService payloadCleanup,
        IOptions<ImportMaintenanceOptions>? maintenance = null,
        TimeProvider? timeProvider = null)
    {
        _queue = queue;
        _taskRepository = taskRepository;
        _scopes = scopes;
        _payloadFileStorage = payloadFileStorage;
        _logger = logger;
        _payloadCleanup = payloadCleanup;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _recoveryMaxInterval = (maintenance?.Value ?? new ImportMaintenanceOptions()).RecoveryMaxInterval;
    }

    /// <inheritdoc />
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        // 起動時に Ready/InProgress 状態のタスクをキューに再投入して復帰させる
        await RestorePendingTasksAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var recoveryStop = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var recovery = ImportMaintenancePolling.RunAsync(RestorePendingTasksAsync,
            ImportMaintenanceOptions.RecoveryInterval, _recoveryMaxInterval, _timeProvider,
            ex => _logger.LogWarning(ex, "実行権が失効したタスクの回復を再試行します。"),
            scanImmediately: false, recoveryStop.Token);
        try
        {
            await foreach (var taskId in _queue.DequeueAsync(stoppingToken))
                await ProcessTaskAsync(taskId, stoppingToken);
        }
        finally
        {
            recoveryStop.Cancel();
            try { await recovery; } catch (OperationCanceledException) when (recoveryStop.IsCancellationRequested) { }
        }
    }

    private async Task RenewProcessingLeaseAsync(Guid taskId, Guid leaseId, CancellationTokenSource execution)
    {
        using var timer = new PeriodicTimer(LeaseRenewalInterval, _timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(execution.Token))
            {
                if (!await _taskRepository.RenewLeaseAsync(taskId, leaseId, execution.Token))
                { execution.Cancel(); return; }
            }
        }
        catch (OperationCanceledException) when (execution.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "実行権を更新できなかったためタスク処理を中断します。TaskId={TaskId}", taskId);
            execution.Cancel();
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
            pendingTasks = await _taskRepository.GetRecoveryCandidatesAsync(leaseCutoff, cursor, cancellationToken);
            if (pendingTasks.Count == 0)
                break;

            found = true;
            foreach (var task in pendingTasks)
            {
                _queue.Enqueue(task.TaskId);
                _logger.LogInformation("タスク {TaskId}（ステータス: {Status}）をキューに再投入しました。", task.TaskId, task.Status);
            }

            var last = pendingTasks[^1];
            cursor = new ImportTaskScanCursor(last.CreatedAt, last.TaskId);
        } while (pendingTasks.Count == ImportTaskScanCursor.PageSize);

        return found;
    }

    private async Task ProcessTaskAsync(Guid taskId, CancellationToken stoppingToken)
    {
        var task = await _taskRepository.GetAsync(taskId, stoppingToken);
        if (task is null)
        {
            _logger.LogWarning("タスク {TaskId} が見つかりませんでした。", taskId);
            return;
        }

        // キャンセル済みのタスクはスキップする
        if (task.Status == ImportTaskStatus.Canceled)
        {
            await _payloadCleanup.CleanupAsync(task, stoppingToken);
            _logger.LogInformation("タスク {TaskId} はキャンセル済みのためスキップします。", taskId);
            return;
        }

        // キュー取得とキャンセルが競合した場合、キャンセル済みの処理を再開しない。
        var leaseId = Guid.NewGuid();
        if (!await _taskRepository.TryStartAsync(taskId, leaseId, stoppingToken)) return;
        task = await _taskRepository.GetAsync(taskId, stoppingToken);
        if (task?.ProcessingLeaseId != leaseId) return;
        using var execution = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var renewal = RenewProcessingLeaseAsync(taskId, leaseId, execution);
        try
        {

            // InProgress に更新
            var now = DateTime.UtcNow;
            task.Status = ImportTaskStatus.InProgress;

            // 既に開始済みのタスクは開始日時を保持する
            if (task.StartedAt is null)
            {
                task.StartedAt = now;
            }

            task.UpdatedAt = now;
            var retainPayload = false;
            try
            {
                await using var scope = _scopes.CreateAsyncScope();
                var context = new ImportTaskContext(taskId, leaseId);
                var authorization = scope.ServiceProvider.GetService<ImportExecutionAuthorization>();
                if (authorization is null || !(await authorization.CheckAsync(context, execution.Token)).ValueOrDefault)
                    throw new ImportAuthorizationException();

                scope.ServiceProvider.GetRequiredService<ImportExecutionContext>().Task = context;

                var importer = scope.ServiceProvider.GetRequiredService<IMovieImportApplicationService>();
                ImportTaskPayload? payload;
                if (string.IsNullOrWhiteSpace(task.PayloadFilePath))
                {
                    var json = await _taskRepository.LoadPayloadAsync(taskId, leaseId, execution.Token);
                    payload = json is null ? null : JsonSerializer.Deserialize<ImportTaskPayload>(json, PayloadJsonOptions);
                }
                else
                {
                    var json = await _payloadFileStorage.LoadAsync(task.PayloadFilePath, execution.Token);
                    payload = JsonSerializer.Deserialize<ImportTaskPayload>(json, PayloadJsonOptions);
                }
                if (payload is null)
                {
                    throw new InvalidOperationException("ペイロードのデシリアライズに失敗しました。");
                }

                var importResult = payload.Type switch
                {
                    "broadcast" when payload.Broadcast is { } request => await ExecuteBroadcastAsync(
                        scope.ServiceProvider, request, context, execution.Token),
                    "csv" => await importer.ImportFromCsvTextAsync(
                        payload.CsvText ?? string.Empty, payload.Provider, payload.DuplicateMode, execution.Token, payload.ContentType),
                    "json" => await importer.ImportFromJsonAsync(
                        payload.Movies ?? [], payload.DuplicateMode, execution.Token),
                    "plaintext" => await importer.ImportFromPlainTextAsync(
                        payload.PlainText ?? string.Empty, payload.Provider, payload.DuplicateMode, execution.Token, payload.ContentType),
                    _ => throw new InvalidOperationException($"不明なペイロード種別: {payload.Type}")
                };

                if (!importResult.IsSuccessful)
                {
                    throw importResult.Error!;
                }

                var result = importResult.Value;
                task.Status = ImportTaskStatus.Completed;
                task.CompletedAt = DateTime.UtcNow;
                task.SuccessCount = result.SuccessCount;
                task.FailureCount = result.FailureCount;
                task.SkipCount = result.SkipCount;
                task.Results = result.Broadcast is { } broadcast
                    ? JsonSerializer.Serialize(broadcast, PayloadJsonOptions)
                    : JsonSerializer.Serialize(result.Results, PayloadJsonOptions);
                task.BroadcastMovieCount = result.Broadcast?.Movies.Count;
                _logger.LogInformation(
                    "タスク {TaskId} が完了しました。成功: {SuccessCount} 件、失敗: {FailureCount} 件、スキップ: {SkipCount} 件。",
                    taskId, result.SuccessCount, result.FailureCount, result.SkipCount);
            }
            catch (ImportAuthorizationException)
            {
                task.Status = ImportTaskStatus.Error;
                task.CompletedAt = DateTime.UtcNow;
                retainPayload = true;
                _logger.LogWarning("タスク {TaskId} の実行権限を確認できなかったため処理を停止しました。", taskId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                task.Status = ImportTaskStatus.Error;
                task.CompletedAt = DateTime.UtcNow;
                _logger.LogError(ex, "タスク {TaskId} の処理中にエラーが発生しました。", taskId);
            }

            task.UpdatedAt = DateTime.UtcNow;
            if (!await _taskRepository.CompleteProcessingAsync(task, leaseId, retainPayload, execution.Token)) return;

            // タスク終了後にペイロードファイルを削除してディスク消費を抑える
            if (!retainPayload && !string.IsNullOrWhiteSpace(task.PayloadFilePath))
            {
                try
                {
                    await _payloadFileStorage.DeleteAsync(task.PayloadFilePath, CancellationToken.None);
                    _logger.LogInformation("タスク {TaskId} のペイロードファイル '{FileName}' を削除しました。", taskId, task.PayloadFilePath);
                }
                catch (Exception ex)
                {
                    // ファイル削除の失敗はタスク自体の完了ステータスには影響させない（警告のみ）
                    _logger.LogWarning(ex, "タスク {TaskId} のペイロードファイル '{FileName}' の削除に失敗しました。", taskId, task.PayloadFilePath);
                }
            }
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested && execution.IsCancellationRequested)
        { _logger.LogWarning("実行権を失ったタスクの結果保存とファイル削除をスキップしました。TaskId={TaskId}", taskId); }
        finally
        {
            execution.Cancel();
            await renewal;
        }
    }

    private static async Task<Result<ImportResult>> ExecuteBroadcastAsync(IServiceProvider services,
        BroadcastImportRequest request, ImportTaskContext context, CancellationToken ct)
    {
        var outcome = await services.GetRequiredService<BroadcastImportApplicationService>().ExecuteAsync(request, context, ct);
        return Result.FromValue(new ImportResult(
            outcome.Rows.Count(row => row.Status == RegisterStatus.Success),
            outcome.Rows.Count(row => row.Status == RegisterStatus.Failure),
            outcome.Rows.Count(row => row.Status == RegisterStatus.Skipped),
            outcome.Movies) { Broadcast = outcome });
    }
}

