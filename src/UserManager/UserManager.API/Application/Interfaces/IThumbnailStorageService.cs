namespace UserManager.API.Application.Interfaces;

/// <summary>
/// サムネイル画像のストレージ操作を抽象化するインターフェース。
/// </summary>
public interface IThumbnailStorageService
{
    /// <summary>
    /// Azure Blob に画像をアップロードします（既存 Blob は上書き）。
    /// </summary>
    Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken ct = default);

    /// <summary>
    /// Blob からストリームと Content-Type を取得します。Blob が存在しない場合は null を返します。
    /// </summary>
    Task<(Stream Stream, string ContentType)?> DownloadAsync(string blobName, CancellationToken ct = default);

    /// <summary>
    /// Blob を削除します。Blob が存在しない場合は無視します。
    /// </summary>
    Task DeleteAsync(string blobName, CancellationToken ct = default);
}
