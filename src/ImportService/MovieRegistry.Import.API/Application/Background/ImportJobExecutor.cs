using System.Text.Json;
using System.Text.Json.Serialization;
using DotNext;
using MovieCollector.Shared.Authorization;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.DTOs;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Infrastructures.Repository;

namespace MovieRegistry.Import.API.Application.Background;

internal enum ImportJobOutcome { Completed, Retryable, PermanentFailure, Busy }

/// <summary>共通のタスク実行、リース管理と最終結果の保存を行う。</summary>
public sealed class ImportJobExecutor(
    IImportTaskRepository taskRepository, IServiceScopeFactory scopes, IPayloadFileStorage storage,
    ImportPayloadCleanupService cleanup, TimeProvider timeProvider, ILogger<ImportJobExecutor> logger)
{
    private static readonly JsonSerializerOptions PayloadJsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
    private static readonly TimeSpan LeaseRenewalInterval = TimeSpan.FromSeconds(30);

    internal async Task<ImportJobOutcome> ExecuteAsync(Guid taskId, CancellationToken stoppingToken)
    {
        try
        {
            return await ProcessAsync(taskId, stoppingToken);
        }
        catch (Exception ex) when (ImportRetryableException.IsTransient(ex) && !stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("一時的な障害でインポートを中断しました。TaskId={TaskId} ErrorType={ErrorType}", taskId, ex.GetType().Name);
            return ImportJobOutcome.Retryable;
        }
    }

    private async Task<ImportJobOutcome> ProcessAsync(Guid taskId, CancellationToken stoppingToken)
    {
        var task = await taskRepository.GetAsync(taskId, stoppingToken);
        if (task is null || task.Status == ImportTaskStatus.Error)
            return ImportJobOutcome.PermanentFailure;
        if (task.Status == ImportTaskStatus.Completed)
            return ImportJobOutcome.Completed;
        if (task.Status == ImportTaskStatus.Canceled)
        {
            await cleanup.CleanupAsync(task, stoppingToken);
            return ImportJobOutcome.Completed;
        }

        var leaseId = Guid.NewGuid();
        if (!await taskRepository.TryStartAsync(taskId, leaseId, stoppingToken))
            return ImportJobOutcome.Busy;

        using var execution = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var renewal = RenewProcessingLeaseAsync(taskId, leaseId, execution);
        DateTime? retryAt = null;
        var completed = false;
        try
        {
            task = await taskRepository.GetAsync(taskId, execution.Token);
            if (task?.ProcessingLeaseId != leaseId)
                return ImportJobOutcome.Busy;

            logger.LogInformation("インポートの実行権を取得しました。TaskId={TaskId} ExecutionCount={ExecutionCount}", taskId, task.ExecutionCount);
            var retainPayload = false;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var services = scope.ServiceProvider;
                var context = new ImportTaskContext(taskId, leaseId);
                var authorization = services.GetRequiredService<ImportExecutionAuthorization>();
                if (!(await authorization.CheckAsync(context, execution.Token)).Value)
                    throw new ImportAuthorizationException();

                var executionContext = services.GetRequiredService<ImportExecutionContext>();
                executionContext.Task = context;
                executionContext.IsResuming = task.ExecutionCount > 1;
                var importer = services.GetRequiredService<IMovieImportApplicationService>();
                ImportTaskPayload? payload;
                if (string.IsNullOrWhiteSpace(task.PayloadFilePath))
                {
                    var json = await taskRepository.LoadPayloadAsync(taskId, leaseId, execution.Token);
                    payload = json is null ? null : JsonSerializer.Deserialize<ImportTaskPayload>(json, PayloadJsonOptions);
                }
                else
                {
                    var json = await storage.LoadAsync(task.PayloadFilePath, execution.Token);
                    payload = JsonSerializer.Deserialize<ImportTaskPayload>(json, PayloadJsonOptions);
                }
                if (payload is null)
                    throw new InvalidDataException("インポートの入力を読み取れませんでした。");

                var token = execution.Token;
                var importResult = payload.Type switch
                {
                    "broadcast" when payload.Broadcast is { } request => await ExecuteBroadcastAsync(services, request, context, executionContext.IsResuming, token),
                    "csv" => await importer.ImportFromCsvTextAsync(
                        payload.CsvText ?? string.Empty, payload.Provider, payload.DuplicateMode, token, payload.ContentType),
                    "json" => await importer.ImportFromJsonAsync(payload.Movies ?? [], payload.DuplicateMode, token),
                    "plaintext" => await importer.ImportFromPlainTextAsync(
                        payload.PlainText ?? string.Empty, payload.Provider, payload.DuplicateMode, token, payload.ContentType),
                    _ => throw new InvalidDataException("インポート種別が無効です。")
                };
                var result = importResult.Value;
                task.Status = ImportTaskStatus.Completed;
                task.SuccessCount = result.SuccessCount;
                task.FailureCount = result.FailureCount;
                task.SkipCount = result.SkipCount;
                task.Results = result.Broadcast is { } broadcast
                    ? JsonSerializer.Serialize(broadcast, PayloadJsonOptions)
                    : JsonSerializer.Serialize(result.Results, PayloadJsonOptions);
                task.BroadcastMovieCount = result.Broadcast?.Movies.Count;
            }
            catch (ImportAuthorizationException)
            {
                task.Status = ImportTaskStatus.Error;
                retainPayload = true;
                logger.LogWarning("インポートの実行権限が拒否されました。TaskId={TaskId}", taskId);
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException ||
                                       !ImportRetryableException.IsTransient(ex))
            {
                task.Status = ImportTaskStatus.Error;
                logger.LogError("インポートを完了できませんでした。TaskId={TaskId} ErrorType={ErrorType}", taskId, ex.GetType().Name);
            }

            task.CompletedAt = DateTime.UtcNow;
            if (!await taskRepository.CompleteProcessingAsync(task, leaseId, retainPayload, execution.Token))
                return ImportJobOutcome.Busy;

            completed = true;
            if (!retainPayload && !string.IsNullOrWhiteSpace(task.PayloadFilePath))
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                try { await storage.DeleteAsync(task.PayloadFilePath, timeout.Token); }
                catch (Exception ex)
                {
                    logger.LogWarning("旧入力を削除できませんでした。TaskId={TaskId} ErrorType={ErrorType}", taskId, ex.GetType().Name);
                }
            }

            logger.LogInformation("インポートを終了しました。TaskId={TaskId} Status={Status} Success={Success} Failure={Failure} Skip={Skip}",
                taskId, task.Status, task.SuccessCount, task.FailureCount, task.SkipCount);
            return task.Status == ImportTaskStatus.Completed ? ImportJobOutcome.Completed : ImportJobOutcome.PermanentFailure;
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested && ImportRetryableException.IsTransient(ex))
        {
            var delay = TimeSpan.FromSeconds(2 << Math.Min(task?.ConsecutiveFailures ?? 0, 5));
            if (ex is ImportRetryableException { RetryAfter: { } retryAfter } && retryAfter > delay)
                delay = retryAfter > TimeSpan.FromDays(1) ? TimeSpan.FromDays(1) : retryAfter;
            retryAt = DateTime.UtcNow.Add(delay);
            logger.LogWarning("一時的な障害でインポートを中断しました。TaskId={TaskId} ErrorType={ErrorType}", taskId, ex.GetType().Name);
            return ImportJobOutcome.Retryable;
        }
        finally
        {
            await execution.CancelAsync();
            await renewal;
            using var release = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                if (!completed)
                    await taskRepository.ReleaseLeaseAsync(taskId, leaseId, retryAt, retryAt.HasValue, release.Token);
            }
            catch (Exception ex) when (ImportRetryableException.IsTransient(ex))
            {
                logger.LogWarning("実行権の解放を確認できませんでした。TaskId={TaskId}", taskId);
            }
        }
    }

    private async Task RenewProcessingLeaseAsync(Guid taskId, Guid leaseId, CancellationTokenSource execution)
    {
        using var timer = new PeriodicTimer(LeaseRenewalInterval, timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(execution.Token))
            {
                if (!await taskRepository.RenewLeaseAsync(taskId, leaseId, execution.Token))
                { execution.Cancel(); return; }
            }
        }
        catch (OperationCanceledException) when (execution.IsCancellationRequested) { }
        catch (Exception ex)
        {
            logger.LogWarning("実行権を更新できなかったためタスク処理を中断します。TaskId={TaskId} ErrorType={ErrorType}", taskId, ex.GetType().Name);
            execution.Cancel();
        }
    }

    private static async Task<Result<ImportResult>> ExecuteBroadcastAsync(IServiceProvider services,
        BroadcastImportRequest request, ImportTaskContext context, bool isResuming, CancellationToken ct)
    {
        var outcome = await services.GetRequiredService<BroadcastImportApplicationService>().ExecuteAsync(request, context, ct, isResuming);
        return Result.FromValue(new ImportResult(
            outcome.Rows.Count(row => row.Status == RegisterStatus.Success),
            outcome.Rows.Count(row => row.Status == RegisterStatus.Failure),
            outcome.Rows.Count(row => row.Status == RegisterStatus.Skipped),
            outcome.Movies) { Broadcast = outcome });
    }
}
