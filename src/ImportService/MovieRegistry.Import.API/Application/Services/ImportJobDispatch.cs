using DotNext;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures.Repository;

namespace MovieRegistry.Import.API.Application.Services;

/// <summary>起動要求の重複を抑止し、受付結果を記録する。</summary>
/// <param name="repository">永続化済みタスクのリポジトリ。</param>
/// <param name="launcher">選択された実行方式のランチャー。</param>
/// <param name="logger">起動結果の記録先。</param>
public sealed class ImportJobDispatch(IImportTaskRepository repository, IImportJobLauncher launcher, ILogger<ImportJobDispatch> logger)
{
    internal async Task LaunchAcceptedAsync(Guid taskId)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await LaunchAsync(taskId, null, timeout.Token); }
        catch (Exception ex) when (ImportRetryableException.IsTransient(ex))
        {
            logger.LogWarning("永続化済みタスクの起動を予約できませんでした。TaskId={TaskId}", taskId);
        }
    }

    internal async Task<Result<bool>> LaunchAsync(Guid taskId, ImportTaskAccess? access, CancellationToken ct)
    {
        var reservation = Guid.NewGuid();
        if (!await repository.TryReserveLaunchAsync(taskId, reservation, access, ct))
            return Result.FromValue(false);

        // 受付の永続化後は、HTTP クライアントの切断とは独立して起動を要求する。
        var result = await launcher.LaunchAsync(taskId, CancellationToken.None);
        if (!result.IsSuccessful)
        {
            var state = result.Error is ImportJobLaunchException { OutcomeUnknown: true } ? "Unknown" : "Failed";
            logger.LogWarning("ジョブの起動を確認できませんでした。TaskId={TaskId} LaunchState={LaunchState}", taskId, state);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try
            {
                await repository.RecordLaunchFailureAsync(taskId, reservation, state, timeout.Token);
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException or TimeoutException or OperationCanceledException)
            {
                logger.LogWarning("ジョブの起動結果を記録できませんでした。TaskId={TaskId}", taskId);
            }
        }

        return result;
    }
}
