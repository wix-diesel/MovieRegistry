using System.Text.Json;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;
using MovieRegistry.ImageJobs;

namespace MovieRegistry.Catalog.API.Application.FileStorage;

/// <summary>既存画像の削除を維持し、非同期ジョブの削除にはキャンセル記録を残します。</summary>
public sealed class ImagePipelineFileStorageService(IFileStorageService legacy, IOptions<ImageJobOptions> options) : IFileStorageService
{
    /// <inheritdoc />
    public Task<string?> UploadImageAsync(Stream fileStream, string storagePath, string contentType, CancellationToken cancellationToken = default)
        => legacy.UploadImageAsync(fileStream, storagePath, contentType, cancellationToken);
    /// <inheritdoc />
    public async Task<bool> DeleteImageAsync(string storagePath, CancellationToken cancellationToken = default)
    {
        var prefix = options.Value.PublicBaseUrl.TrimEnd('/') + "/";
        if (prefix.Length <= 1 || !storagePath.StartsWith(prefix, StringComparison.Ordinal))
            return await legacy.DeleteImageAsync(storagePath, cancellationToken);
        var key = storagePath[prefix.Length..];
        if (!ImageJobStorage.IsValidKey(key)) return await legacy.DeleteImageAsync(storagePath, cancellationToken);
        var store = new ImageJobStorage(options);
        await store.Blob(store.Options.StatusContainer, key).UploadAsync(
            BinaryData.FromString(JsonSerializer.Serialize(new ImageJobResult("Deleted"), ImageJobStorage.Json)),
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = "application/json" } }, cancellationToken);
        await store.Blob(store.Options.InputContainer, key).DeleteIfExistsAsync(cancellationToken: cancellationToken);
        await store.Blob(store.Options.OutputContainer, key).DeleteIfExistsAsync(cancellationToken: cancellationToken);
        return true;
    }
}
