namespace MovieRegister.Options;

/// <summary>
/// TMDB 連携用の設定値。
/// </summary>
public class TmdbOptions
{
	/// <summary>
	/// TMDB API のベース URL。
	/// </summary>
	public string BaseUrl { get; set; } = "https://api.themoviedb.org/3/";

	/// <summary>
	/// TMDB API キー。
	/// </summary>
	public string ApiKey { get; set; } = string.Empty;

	/// <summary>
	/// 取得する情報の言語。
	/// </summary>
	public string Language { get; set; } = "ja-JP";

	/// <summary>
	/// 画像パスを組み立てる際のベース URL。
	/// </summary>
	public string ImageBaseUrl { get; set; } = "https://image.tmdb.org/t/p/original";

	/// <summary>
	/// 一度に詳細取得する人物の最大数。
	/// </summary>
	public int MaxPeople { get; set; } = 40;
}
