using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace MovieRegistry.Import.API.Application.Services;

/// <summary>
/// <see cref="IMovieImportQueue"/> の <see cref="Channel{T}"/> ベースの実装。
/// </summary>
public sealed class MovieImportQueue : IMovieImportQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(
        new UnboundedChannelOptions { SingleReader = true });

    // _enqueuedIds はチャネルに在籍中のタスク ID を管理するセット。
    // Enqueue で追加し、DequeueAsync で読み取った時点（yield・skip どちらでも）に削除する。
    // TryRemove では _enqueuedIds から削除できた場合のみ _removedIds に追加することで、
    // 既にキューから取り出されたエントリが _removedIds に残り続けるメモリリークを防ぐ。
    private readonly ConcurrentDictionary<Guid, byte> _enqueuedIds = new();

    // _removedIds はキャンセル済みタスク ID を一時保持するセット。
    // DequeueAsync でスキップ時に原子的に削除されるため、エントリは Channel の消費とともに解放される。
    private readonly ConcurrentDictionary<Guid, byte> _removedIds = new();

    /// <inheritdoc />
    public void Enqueue(Guid taskId)
    {
        if (!_enqueuedIds.TryAdd(taskId, 0)) return;
        _channel.Writer.TryWrite(taskId);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<Guid> DequeueAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var taskId in _channel.Reader.ReadAllAsync(cancellationToken))
        {
            // Channel から取り出した時点で在籍管理から削除する
            _enqueuedIds.TryRemove(taskId, out _);

            // キャンセルされたタスクはスキップする
            if (_removedIds.TryRemove(taskId, out _))
            {
                continue;
            }

            yield return taskId;
        }
    }

    /// <inheritdoc />
    public bool TryRemove(Guid taskId)
    {
        // 在籍管理から削除できた場合のみキャンセル対象として登録する。
        // 既にキューから取り出された ID は登録しないことでメモリリークを防ぐ。
        if (!_enqueuedIds.TryRemove(taskId, out _))
        {
            return false;
        }

        _removedIds.TryAdd(taskId, 0);
        return true;
    }
}
