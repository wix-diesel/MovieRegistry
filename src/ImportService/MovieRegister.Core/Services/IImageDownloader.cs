namespace MovieRegister.Services;

/// <summary>
/// 外部 URL から画像をダウンロードするインターフェース。
/// </summary>
public interface IImageDownloader
{
	/// <summary>
	/// 指定した URL の画像をダウンロードする。
	/// </summary>
	/// <param name="url">画像の URL。</param>
	/// <param name="cancellationToken">キャンセル トークン。</param>
	Task<DownloadedImage> DownloadAsync(string url, CancellationToken cancellationToken);
}

/// <summary>
/// ダウンロードした画像データ。
/// </summary>
/// <param name="Content">画像のバイナリ データ。</param>
/// <param name="FileName">ファイル名。</param>
/// <param name="ContentType">コンテンツ タイプ。</param>
public sealed record DownloadedImage(byte[] Content, string FileName, string ContentType);
