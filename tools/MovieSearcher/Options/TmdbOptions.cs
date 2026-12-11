namespace MovieSearcher.Options;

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
}
