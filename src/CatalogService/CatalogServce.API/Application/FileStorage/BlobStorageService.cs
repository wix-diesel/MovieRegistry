using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace MovieRegistry.Catalog.API.Application.FileStorage
{
    /// <summary>
    /// Azure Blob Storage に直接画像を保存する <see cref="IFileStorageService"/> の実装。
    /// </summary>
    public sealed class BlobStorageService : IFileStorageService
    {
        private readonly BlobContainerClient _containerClient;
        private readonly ILogger<BlobStorageService> _logger;

        /// <summary>
        /// <see cref="BlobStorageService"/> のコンストラクタ。
        /// </summary>
        public BlobStorageService(
            BlobServiceClient blobServiceClient,
            IConfiguration configuration,
            ILogger<BlobStorageService> logger)
        {
            var containerName = configuration["BlobStorage:ContainerName"] ?? "images";
            _containerClient = blobServiceClient.GetBlobContainerClient(containerName);
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<string?> UploadImageAsync(
            Stream fileStream,
            string storagePath,
            string contentType,
            CancellationToken cancellationToken = default)
        {
            // 渡された相対パスをそのまま Blob 名（キー）として使用する
            var blobName = NormalizeBlobName(storagePath);
            var blobClient = _containerClient.GetBlobClient(blobName);

            try
            {
                await _containerClient.CreateIfNotExistsAsync(
                    PublicAccessType.Blob,
                    cancellationToken: cancellationToken).ConfigureAwait(false);

                if (fileStream.CanSeek)
                {
                    fileStream.Position = 0;
                }

                var options = new BlobUploadOptions
                {
                    HttpHeaders = new BlobHttpHeaders { ContentType = contentType },
                };
                await blobClient.UploadAsync(fileStream, options, cancellationToken).ConfigureAwait(false);

                var url = NormalizeUrl(blobClient.Uri.ToString());
                _logger.LogInformation("Azure Blob Storage に画像を保存しました: {Url}", url);
                return url;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Azure Blob Storage への画像アップロード中にエラーが発生しました。BlobName={BlobName}", blobName);
                return null;
            }
        }

        /// <inheritdoc />
        public async Task<bool> DeleteImageAsync(string storagePath, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(storagePath))
            {
                _logger.LogWarning("Blob Storage 画像削除に無効なパスが渡されました。");
                return false;
            }

            var blobName = ExtractBlobName(storagePath);
            if (blobName is null)
            {
                _logger.LogWarning("管理ストレージ外の画像削除を拒否しました。");
                return false;
            }

            try
            {
                var blobClient = _containerClient.GetBlobClient(blobName);
                var result = await blobClient.DeleteIfExistsAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                if (result.Value)
                {
                    _logger.LogInformation("Blob Storage の画像を削除しました。BlobName={BlobName}", blobName);
                    return true;
                }

                _logger.LogWarning("削除対象の Blob が見つかりませんでした。StoragePath={StoragePath}", storagePath);
                return false;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Blob Storage 画像削除中にエラーが発生しました。StoragePath={StoragePath}", storagePath);
                return false;
            }
        }

        /// <summary>
        /// Docker 開発環境の Azurite エンドポイントで使われる host.docker.internal を
        /// ブラウザからアクセス可能な localhost に変換します。
        /// </summary>
        private static string NormalizeUrl(string url) =>
            url.Replace("host.docker.internal", "localhost", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// 相対パスを Blob 名（キー）として正規化します。
        /// バックスラッシュをスラッシュに変換し、先頭のスラッシュを除去します。
        /// </summary>
        private static string NormalizeBlobName(string storagePath) =>
            storagePath.Replace('\\', '/').TrimStart('/');

        /// <summary>
        /// ストレージパスからブロブ名（キー）を抽出します。
        /// フル URL とファイル名のみの両方の形式に対応し、
        /// <c>movies/123/45.jpg</c> のようなフォルダ階層を保持します。
        /// </summary>
        private string? ExtractBlobName(string storagePath)
        {
            string blobName;
            if (Uri.TryCreate(storagePath, UriKind.Absolute, out var uri))
            {
                var containerUri = new Uri(NormalizeUrl(_containerClient.Uri.ToString()));
                var candidateUri = new Uri(NormalizeUrl(uri.ToString()));
                var prefix = containerUri.AbsolutePath.TrimEnd('/') + "/";
                if (candidateUri.Scheme is not ("http" or "https") ||
                    !string.Equals(candidateUri.GetLeftPart(UriPartial.Authority), containerUri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase) ||
                    !candidateUri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return null;
                }
                blobName = Uri.UnescapeDataString(candidateUri.AbsolutePath[prefix.Length..]);
            }
            else
            {
                // 相対キーはアップロード時の実キーそのもの。URLデコードや正規化で別のBlobを指させない。
                blobName = storagePath;
            }
            if (blobName.StartsWith('/') || blobName.Contains('\\') || blobName.Contains(':') ||
                blobName.Split('/').Any(segment => segment is "." or ".." || string.IsNullOrWhiteSpace(segment)))
            {
                return null;
            }
            return blobName;
        }
    }
}

