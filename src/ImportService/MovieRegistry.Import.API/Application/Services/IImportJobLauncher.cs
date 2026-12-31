using DotNext;

namespace MovieRegistry.Import.API.Application.Services;

/// <summary>永続化済みのインポートタスクの実行を要求する。</summary>
public interface IImportJobLauncher
{
    /// <summary>指定したタスクの起動を要求し、受付結果を返す。</summary>
    Task<Result<bool>> LaunchAsync(Guid taskId, CancellationToken ct);
}

internal sealed class LocalImportJobLauncher(IMovieImportQueue? queue = null) : IImportJobLauncher
{
    /// <inheritdoc />
    public Task<Result<bool>> LaunchAsync(Guid taskId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        queue?.Enqueue(taskId);
        return Task.FromResult(Result.FromValue(true));
    }
}
