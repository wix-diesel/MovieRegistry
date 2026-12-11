using System.Globalization;
using MovieSearcher.Tmdb;

namespace MovieSearcher.Strategies;

/// <summary>
/// TMDB を使用して映画を検索する戦略。
/// </summary>
public sealed class TmdbMovieSearchStrategy : IMovieSearchStrategy
{
	private readonly ITmdbSearchApiClient _client;

	/// <summary>
	/// <see cref="TmdbMovieSearchStrategy"/> の新しいインスタンスを生成する。
	/// </summary>
	public TmdbMovieSearchStrategy(ITmdbSearchApiClient client)
	{
		_client = client;
	}

	/// <inheritdoc />
	public string ExternalIdColumnName => "TMDB ID";

	/// <inheritdoc />
	public async Task<string?> SearchUniqueIdAsync(string title, CancellationToken cancellationToken)
	{
		var response = await _client.SearchMovieAsync(title, cancellationToken);

		// ヒット件数が1件のみの場合、その TMDB ID を返す
		if (response.TotalResults == 1)
		{
			return response.Results[0].Id.ToString(CultureInfo.InvariantCulture);
		}

		// 複数件ヒットした場合、空白を除去してタイトルが完全一致する作品を探す
		if (response.TotalResults > 1)
		{
			var normalizedTitle = NormalizeTitle(title);
			var exactMatches = response.Results
				.Where(r => NormalizeTitle(r.Title) == normalizedTitle)
				.ToList();

			// 完全一致が1件のみの場合、その TMDB ID を返す
			if (exactMatches.Count == 1)
			{
				return exactMatches[0].Id.ToString(CultureInfo.InvariantCulture);
			}
		}

		// 0件または一意に特定できない場合は null を返す
		return null;
	}

	/// <summary>
	/// タイトルの半角・全角スペースを除去して正規化する。
	/// </summary>
	private static string NormalizeTitle(string title) =>
		title.Replace(" ", string.Empty, StringComparison.Ordinal)
			.Replace("\u3000", string.Empty, StringComparison.Ordinal);
}
