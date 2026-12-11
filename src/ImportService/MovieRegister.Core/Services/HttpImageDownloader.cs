using System.Buffers;
using Microsoft.Extensions.Options;
using MovieRegister.Options;

namespace MovieRegister.Services;

/// <summary>
/// HTTP 経由で外部 URL から画像をダウンロードする実装。
/// </summary>
public sealed class HttpImageDownloader : IImageDownloader
{
	private const string DefaultFileName = "image.jpg";
	private const string DefaultContentType = "image/jpeg";

	private readonly HttpClient _httpClient;
	private readonly int _maxBytes;
	private readonly TimeSpan _timeout;

	/// <summary>
	/// <see cref="HttpImageDownloader"/> の新しいインスタンスを生成する。
	/// </summary>
	public HttpImageDownloader(HttpClient httpClient, IOptions<ImageDownloadLimitsOptions>? options = null)
	{
		_httpClient = httpClient;
		var limits = options?.Value ?? new ImageDownloadLimitsOptions();
		if (limits.MaxBytes is <= 0 or > 10 * 1024 * 1024 || limits.Timeout <= TimeSpan.Zero || limits.Timeout > TimeSpan.FromMinutes(5))
		{
			throw new ArgumentException("画像取得の容量または時間の上限が不正です。", nameof(options));
		}
		_maxBytes = limits.MaxBytes;
		_timeout = limits.Timeout;
	}

	/// <inheritdoc />
	public async Task<DownloadedImage> DownloadAsync(string url, CancellationToken cancellationToken)
	{
		using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
		deadline.CancelAfter(_timeout);
		try
		{
			using var response = await _httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
			response.EnsureSuccessStatusCode();
			if (response.Content.Headers.ContentLength > _maxBytes)
			{
				throw new InvalidDataException("画像の取得サイズが上限を超えています。");
			}

			await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
			using var content = new MemoryStream();
			var buffer = ArrayPool<byte>.Shared.Rent(81920);
			try
			{
				while (true)
				{
					var count = (int)Math.Min(buffer.Length, _maxBytes - content.Length + 1);
					var read = await stream.ReadAsync(buffer.AsMemory(0, count), deadline.Token).ConfigureAwait(false);
					if (read == 0) break;
					if (content.Length + read > _maxBytes)
					{
						throw new InvalidDataException("画像の取得サイズが上限を超えています。");
					}
					content.Write(buffer, 0, read);
				}
			}
			finally { ArrayPool<byte>.Shared.Return(buffer); }
			var contentType = response.Content.Headers.ContentType?.MediaType ?? DefaultContentType;
			return new DownloadedImage(content.ToArray(), ResolveFileName(url), contentType);
		}
		catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
		{
			// 画像単体の時間切れをホスト停止と区別し、取り込み全体を停止させない。
			throw new TimeoutException("画像の取得時間が上限を超えました。", ex);
		}
	}

	/// <summary>
	/// URL のパス末尾からファイル名を解決する。解決できない場合は既定のファイル名を返す。
	/// </summary>
	private static string ResolveFileName(string url)
	{
		if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
		{
			var fileName = Path.GetFileName(uri.AbsolutePath);
			if (!string.IsNullOrWhiteSpace(fileName))
			{
				return fileName;
			}
		}

		return DefaultFileName;
	}
}
