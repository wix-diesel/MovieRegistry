using System.Text;

namespace MovieSearcher.Tmdb;

/// <summary>
/// TMDB API リクエスト URI を構築するためのヘルパークラス。
/// </summary>
public static class TmdbUriHelper
{
	/// <summary>
	/// TMDB API へのリクエスト URI を構築する。
	/// </summary>
	/// <param name="baseAddress">ベース URL。</param>
	/// <param name="apiKey">TMDB API キー。未設定の場合はクエリに含まれない。</param>
	/// <param name="relativePath">相対パス（例: "search/movie"）。</param>
	/// <param name="query">クエリパラメーター。値が空の場合は省略される。</param>
	/// <returns>構築された URI。</returns>
	public static Uri BuildUri(Uri baseAddress, string? apiKey, string relativePath, IReadOnlyDictionary<string, string?> query)
	{
		var baseUri = new Uri(baseAddress, relativePath);
		var queryPairs = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
		foreach (var pair in query)
		{
			if (!string.IsNullOrEmpty(pair.Value))
			{
				queryPairs[pair.Key] = pair.Value;
			}
		}

		if (!string.IsNullOrWhiteSpace(apiKey))
		{
			queryPairs["api_key"] = apiKey;
		}

		if (queryPairs.Count == 0)
		{
			return baseUri;
		}

		var builder = new StringBuilder();
		foreach (var pair in queryPairs)
		{
			if (builder.Length > 0)
			{
				builder.Append('&');
			}

			builder.Append(Uri.EscapeDataString(pair.Key));
			builder.Append('=');
			builder.Append(Uri.EscapeDataString(pair.Value ?? string.Empty));
		}

		var uriBuilder = new UriBuilder(baseUri)
		{
			Query = builder.ToString()
		};

		return uriBuilder.Uri;
	}
}
