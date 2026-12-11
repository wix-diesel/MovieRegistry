using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using UserManager.API.Application.Interfaces;

namespace UserManager.API.Infrastructure.Storage;

/// <summary>
/// Azure Blob Storage を使用したサムネイル画像ストレージサービス。
/// </summary>
public class AzureThumbnailStorageService : IThumbnailStorageService
{
    private readonly BlobServiceClient _blobServiceClient;
    private readonly string _containerName;

    public AzureThumbnailStorageService(BlobServiceClient blobServiceClient, string containerName)
    {
        _blobServiceClient = blobServiceClient;
        _containerName = containerName;
    }

    /// <summary>
    /// Azure Blob に画像をアップロードします（既存 Blob は上書き）。
    /// </summary>
    public async Task UploadAsync(string blobName, Stream content, string contentType, CancellationToken ct = default)
    {
        var containerClient = _blobServiceClient.GetBlobContainerClient(_containerName);
        await containerClient.CreateIfNotExistsAsync(cancellationToken: ct).ConfigureAwait(false);

        var blobClient = containerClient.GetBlobClient(blobName);
        var headers = new BlobHttpHeaders { ContentType = contentType };
        await blobClient.UploadAsync(content, new BlobUploadOptions { HttpHeaders = headers }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Blob からストリームと Content-Type を取得します。Blob が存在しない場合は null を返します。
    /// </summary>
    public async Task<(Stream Stream, string ContentType)?> DownloadAsync(string blobName, CancellationToken ct = default)
    {
        var containerClient = _blobServiceClient.GetBlobContainerClient(_containerName);
        var blobClient = containerClient.GetBlobClient(blobName);

        if (!await blobClient.ExistsAsync(ct).ConfigureAwait(false))
            return null;

        var response = await blobClient.DownloadStreamingAsync(cancellationToken: ct).ConfigureAwait(false);
        var contentType = response.Value.Details.ContentType ?? "application/octet-stream";
        return (response.Value.Content, contentType);
    }

    /// <summary>
    /// Blob を削除します。Blob が存在しない場合は無視します。
    /// </summary>
    public async Task DeleteAsync(string blobName, CancellationToken ct = default)
    {
        var containerClient = _blobServiceClient.GetBlobContainerClient(_containerName);
        var blobClient = containerClient.GetBlobClient(blobName);
        await blobClient.DeleteIfExistsAsync(cancellationToken: ct).ConfigureAwait(false);
    }
}
