using System.Text.Json.Serialization;

namespace MovieSearcher.Tmdb.Dto;

/// <summary>
/// TMDB 映画検索レスポンス。
/// </summary>
public sealed class TmdbSearchResponse
{
	[JsonPropertyName("page")]
	public int Page { get; set; }

	[JsonPropertyName("results")]
	public List<TmdbSearchResult> Results { get; set; } = new();

	[JsonPropertyName("total_results")]
	public int TotalResults { get; set; }

	[JsonPropertyName("total_pages")]
	public int TotalPages { get; set; }
}

/// <summary>
/// TMDB 映画検索結果の1件分。
/// </summary>
public sealed class TmdbSearchResult
{
	[JsonPropertyName("id")]
	public int Id { get; set; }

	[JsonPropertyName("title")]
	public string Title { get; set; } = string.Empty;

	[JsonPropertyName("original_title")]
	public string OriginalTitle { get; set; } = string.Empty;

	[JsonPropertyName("release_date")]
	public string? ReleaseDate { get; set; }
}
