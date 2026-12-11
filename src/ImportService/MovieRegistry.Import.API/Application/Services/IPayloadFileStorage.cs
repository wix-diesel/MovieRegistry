namespace MovieRegistry.Import.API.Application.Services;

/// <summary>
/// インポートタスクのペイロードをファイルとして保存・読み込むストレージサービスのインターフェース。
/// DB には <see cref="SaveAsync"/> が返すファイル名（相対）のみを保持し、フルパスは実装クラスが管理する。
/// </summary>
public interface IPayloadFileStorage
{
    /// <summary>
    /// ペイロードの JSON テキストをファイルに保存し、ファイル名（相対）を返す。
    /// </summary>
    /// <param name="taskId">タスク ID。ファイル名に使用する。</param>
    /// <param name="payloadJson">保存するペイロードの JSON テキスト。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <returns>保存したファイル名（相対）。DB に記録する値として使用する。</returns>
    Task<string> SaveAsync(Guid taskId, string payloadJson, CancellationToken cancellationToken);

    /// <summary>
    /// 指定されたファイル名（相対）のペイロード JSON テキストを読み込む。
    /// </summary>
    /// <param name="fileName">読み込むファイルのファイル名（相対）。<see cref="SaveAsync"/> が返した値を渡す。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <returns>ペイロードの JSON テキスト。</returns>
    Task<string> LoadAsync(string fileName, CancellationToken cancellationToken);

    /// <summary>
    /// 指定されたファイル名（相対）のペイロードファイルを削除する。
    /// ファイルが存在しない場合は何もしない。
    /// </summary>
    /// <param name="fileName">削除するファイルのファイル名（相対）。<see cref="SaveAsync"/> が返した値を渡す。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    Task DeleteAsync(string fileName, CancellationToken cancellationToken);
}
