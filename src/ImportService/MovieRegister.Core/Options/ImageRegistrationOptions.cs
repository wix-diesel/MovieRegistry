namespace MovieRegister.Options;

/// <summary>
/// 画像登録方法の設定値。
/// </summary>
public class ImageRegistrationOptions
{
	/// <summary>
	/// 画像の登録モード。既定値は外部 URL をそのまま登録する。
	/// </summary>
	public ImageRegistrationMode Mode { get; set; } = ImageRegistrationMode.ExternalUrl;
}

/// <summary>
/// 画像の登録モード。
/// </summary>
public enum ImageRegistrationMode
{
	/// <summary>
	/// 外部 URL をそのまま カタログ API に渡して登録する。
	/// </summary>
	ExternalUrl,

	/// <summary>
	/// 画像をダウンロードし、ファイルとして カタログ API にアップロードする。
	/// </summary>
	Upload
}
