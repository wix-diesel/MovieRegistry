namespace MovieRegistry.Catalog.API.Application.FileStorage
{
    /// <summary>
    /// 画像ストレージ（Azure Blob Storage 等）へ画像を保存・削除するサービスのインターフェース。
    /// </summary>
    public interface IFileStorageService
    {
        /// <summary>
        /// ストリームから画像をストレージにアップロードし、アクセス用の URL を返します。
        /// 失敗した場合は null を返します。
        /// </summary>
        /// <param name="fileStream">アップロードするファイルのストリーム。</param>
        /// <param name="storagePath">
        /// ストレージ上の相対パス（キー）。フォルダ階層を含めることができます（例: <c>movies/123/45.jpg</c>）。
        /// 呼び出し側がパスの一意性を保証します。
        /// </param>
        /// <param name="contentType">ファイルの MIME タイプ。</param>
        /// <param name="cancellationToken">キャンセル トークン。</param>
        /// <returns>保存された画像のアクセス用 URL。失敗時は null。</returns>
        Task<string?> UploadImageAsync(Stream fileStream, string storagePath, string contentType, CancellationToken cancellationToken = default);

        /// <summary>
        /// ストレージ上の画像を削除します。
        /// </summary>
        /// <param name="storagePath">削除対象のストレージパス（ファイル名またはフルURL）。</param>
        /// <param name="cancellationToken">キャンセル トークン。</param>
        /// <returns>削除に成功した場合は true。失敗時は false。</returns>
        Task<bool> DeleteImageAsync(string storagePath, CancellationToken cancellationToken = default);

    }
}
