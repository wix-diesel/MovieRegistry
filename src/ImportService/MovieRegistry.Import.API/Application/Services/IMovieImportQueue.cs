namespace MovieRegistry.Import.API.Application.Services;

/// <summary>
/// 映画インポートタスクを非同期処理するためのキュー インターフェース。
/// </summary>
public interface IMovieImportQueue
{
    /// <summary>
    /// タスク ID をキューに追加する。
    /// </summary>
    /// <param name="taskId">処理するタスクの ID。</param>
    void Enqueue(Guid taskId);

    /// <summary>
    /// キューからタスク ID を非同期で読み取る。
    /// </summary>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <returns>キューから取り出したタスク ID を返す非同期列挙子。</returns>
    IAsyncEnumerable<Guid> DequeueAsync(CancellationToken cancellationToken);

    /// <summary>
    /// キューから指定されたタスク ID を削除する。
    /// キューに該当タスクが存在した場合は以降の処理がスキップされる。
    /// </summary>
    /// <param name="taskId">削除するタスクの ID。</param>
    /// <returns>削除対象として登録できた場合は true、既に登録済みの場合は false。</returns>
    bool TryRemove(Guid taskId);
}
