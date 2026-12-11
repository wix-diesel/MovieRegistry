namespace MovieRegistry.Catalog.API.Application.FileStorage
{
    /// <summary>
    /// ローカルファイルシステムに画像を保存する <see cref="IFileStorageService"/> の実装。
    /// FileStorage サービスが未設定の場合のフォールバックとして使用します。
    /// </summary>
    public sealed class LocalFileStorageService : IFileStorageService
    {
        private readonly ILogger<LocalFileStorageService> _logger;
        private readonly IWebHostEnvironment _env;
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly Uri? _publicBaseUri;

        private const string ImagesSubFolder = "images";

        /// <summary>
        /// <see cref="LocalFileStorageService"/> のコンストラクタ。
        /// </summary>
        public LocalFileStorageService(
            ILogger<LocalFileStorageService> logger,
            IWebHostEnvironment env,
            IHttpContextAccessor httpContextAccessor,
            IConfiguration? configuration = null)
        {
            _logger = logger;
            _env = env;
            _httpContextAccessor = httpContextAccessor;
            var publicBaseUrl = configuration?["LocalFileStorage:PublicBaseUrl"];
            if (!string.IsNullOrWhiteSpace(publicBaseUrl))
            {
                if (!Uri.TryCreate(publicBaseUrl.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var baseUri) ||
                    baseUri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(baseUri.UserInfo) ||
                    !string.IsNullOrEmpty(baseUri.Query) || !string.IsNullOrEmpty(baseUri.Fragment))
                    throw new ArgumentException("LocalFileStorage:PublicBaseUrl が不正です。", nameof(configuration));
                _publicBaseUri = baseUri;
            }
        }

        /// <inheritdoc />
        public async Task<string?> UploadImageAsync(
            Stream fileStream,
            string storagePath,
            string contentType,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var relativePath = NormalizeRelativePath(storagePath);
                var localPath = ResolveUploadFilePath(storagePath, relativePath);
                var directory = Path.GetDirectoryName(localPath)!;
                Directory.CreateDirectory(directory);

                if (fileStream.CanSeek)
                {
                    fileStream.Position = 0;
                }

                await using var fs = new FileStream(localPath, FileMode.Create, FileAccess.Write, FileShare.None);
                await fileStream.CopyToAsync(fs, cancellationToken).ConfigureAwait(false);

                var url = BuildUrl(relativePath);
                _logger.LogInformation("画像をローカルに保存しました: {LocalPath}, URL: {Url}", localPath, url);
                return url;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "ローカルへの画像保存中にエラーが発生しました。");
                return null;
            }
        }

        /// <summary>アップロード先を画像ディレクトリ配下の相対パスに限定します。</summary>
        private string ResolveUploadFilePath(string storagePath, string relativePath)
        {
            var segments = relativePath.Split('/');
            if (string.IsNullOrWhiteSpace(storagePath) || Path.IsPathRooted(storagePath) ||
                storagePath.Contains(':') || segments.Any(segment => string.IsNullOrWhiteSpace(segment) || segment is "." or ".."))
            {
                throw new ArgumentException("画像の保存先が不正です。", nameof(storagePath));
            }

            var root = Path.GetFullPath(Path.Combine(_env.WebRootPath ?? _env.ContentRootPath, ImagesSubFolder));
            var fullPath = Path.GetFullPath(ResolveFilePath(relativePath));
            var relative = Path.GetRelativePath(root, fullPath);
            if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new ArgumentException("画像の保存先が許可されたディレクトリの外です。", nameof(storagePath));
            }
            return fullPath;
        }

        /// <inheritdoc />
        public Task<bool> DeleteImageAsync(string storagePath, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(storagePath))
            {
                return Task.FromResult(false);
            }

            var localPath = ResolveFilePathFromStoragePath(storagePath);
            if (localPath is null)
            {
                _logger.LogWarning("削除対象のローカル画像が見つかりませんでした。StoragePath: {StoragePath}", storagePath);
                return Task.FromResult(false);
            }

            if (!File.Exists(localPath))
            {
                _logger.LogWarning("削除対象のローカル画像ファイルが存在しません。Path: {Path}", localPath);
                return Task.FromResult(false);
            }

            try
            {
                File.Delete(localPath);
                _logger.LogInformation("ローカル画像を削除しました: {Path}", localPath);
                return Task.FromResult(true);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "ローカル画像の削除中にエラーが発生しました。Path: {Path}", localPath);
                return Task.FromResult(false);
            }
        }

        /// <summary>
        /// 相対パス（フォルダ階層を含む）からローカルファイルパスを解決するヘルパーメソッド。
        /// </summary>
        private string ResolveFilePath(string relativePath)
        {
            var root = _env.WebRootPath ?? _env.ContentRootPath;
            var segments = relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            return Path.Combine(new[] { root, ImagesSubFolder }.Concat(segments).ToArray());
        }

        /// <summary>
        /// ストレージパス（フル URL またはパス文字列）からローカルファイルパスを解決します。
        /// <c>images/</c> 以降のフォルダ階層を保持します。見つからない場合は null を返します。
        /// </summary>
        private string? ResolveFilePathFromStoragePath(string storagePath)
        {
            string path;
            if (Uri.TryCreate(storagePath, UriKind.Absolute, out var uri))
            {
                var baseUri = GetPublicBaseUri();
                var absolutePrefix = baseUri is null ? null : new Uri(baseUri, ImagesSubFolder + "/").AbsolutePath;
                if (uri.Scheme is not ("http" or "https") || baseUri is null ||
                    !string.Equals(uri.GetLeftPart(UriPartial.Authority), baseUri.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase) ||
                    !uri.AbsolutePath.StartsWith(absolutePrefix!, StringComparison.Ordinal))
                {
                    return null;
                }
                path = Uri.UnescapeDataString(uri.AbsolutePath[absolutePrefix!.Length..]);
            }
            else
            {
                path = storagePath.Replace('\\', '/').TrimStart('/');
            }

            // images サブフォルダ以降の相対パスを取り出す
            var prefix = ImagesSubFolder + "/";
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                path = path[prefix.Length..];
            }

            if (string.IsNullOrEmpty(path) || path.Contains(':') ||
                path.Replace('\\', '/').Split('/').Any(segment => segment is "." or ".." || string.IsNullOrWhiteSpace(segment)))
            {
                return null;
            }

            var root = Path.GetFullPath(Path.Combine(_env.WebRootPath ?? _env.ContentRootPath, ImagesSubFolder));
            var fullPath = Path.GetFullPath(ResolveFilePath(path));
            var relative = Path.GetRelativePath(root, fullPath);
            return Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                ? null
                : fullPath;
        }

        /// <summary>
        /// 相対パスを正規化します。バックスラッシュをスラッシュに変換し、先頭のスラッシュを除去します。
        /// </summary>
        private static string NormalizeRelativePath(string storagePath) =>
            storagePath.Replace('\\', '/').TrimStart('/');

        /// <summary>
        /// 保存した画像にアクセスするための URL を生成します。
        /// </summary>
        private string BuildUrl(string relativePath)
        {
            if (_publicBaseUri is not null)
            {
                return $"{_publicBaseUri.AbsoluteUri}{ImagesSubFolder}/{relativePath}";
            }
            var request = _httpContextAccessor.HttpContext?.Request;
            if (request is null)
            {
                return $"/{ImagesSubFolder}/{relativePath}";
            }

            return $"{request.Scheme}://{request.Host}/{ImagesSubFolder}/{relativePath}";
        }

        /// <summary>設定済みの公開URLを優先し、未設定時だけ現在のリクエストから補完します。</summary>
        private Uri? GetPublicBaseUri()
        {
            if (_publicBaseUri is not null) return _publicBaseUri;
            var request = _httpContextAccessor.HttpContext?.Request;
            return request is null ? null : new Uri($"{request.Scheme}://{request.Host}/");
        }

    }
}

