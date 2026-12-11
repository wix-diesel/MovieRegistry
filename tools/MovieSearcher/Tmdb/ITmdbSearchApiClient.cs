using MovieSearcher.Tmdb.Dto;

namespace MovieSearcher.Tmdb;

/// <summary>
/// TMDB 映画検索 API クライアントのインターフェース。
/// </summary>
public interface ITmdbSearchApiClient
{
	/// <summary>
	/// 映画タイトルで検索する。
	/// </summary>
	/// <param name="title">検索する映画タイトル。</param>
	/// <param name="cancellationToken">キャンセル トークン。</param>
	/// <returns>検索結果。</returns>
	Task<TmdbSearchResponse> SearchMovieAsync(string title, CancellationToken cancellationToken);
}
