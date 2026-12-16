using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MovieRegister.Options;
using MovieRegister.Services;
using MovieRegister.Tmdb.Dto;

namespace MovieRegister.Tmdb;

/// <summary>
/// TMDB API クライアント。
/// </summary>
public sealed class TmdbApiClient
{
	private readonly HttpClient _httpClient;
	private readonly IOptions<TmdbOptions> _options;
	private readonly ILogger<TmdbApiClient> _logger;
	private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

	/// <summary>
	/// <see cref="TmdbApiClient"/> の新しいインスタンスを生成する。
	/// </summary>
	public TmdbApiClient(HttpClient httpClient, IOptions<TmdbOptions> options, ILogger<TmdbApiClient> logger)
	{
		_httpClient = httpClient;
		_options = options;
		_logger = logger;
	}

	/// <summary>
	/// コンテンツ（映画またはTV）の詳細を取得する。
	/// </summary>
	/// <param name="contentId">TMDB 上のコンテンツ ID。</param>
	/// <param name="cancellationToken">キャンセル トークン。</param>
	/// <param name="contentType">コンテンツ種別。</param>
	public async Task<TmdbMovieResponse> GetMovieAsync(string contentId, CancellationToken cancellationToken, ExternalContentType contentType = ExternalContentType.Movie)
	{
		var query = new Dictionary<string, string?>
		{
			["append_to_response"] = "credits,images,external_ids",
			["language"] = _options.Value.Language,
			["include_image_language"] = "ja,en,null"
		};
		var endpoint = contentType == ExternalContentType.Tv ? "tv" : "movie";
		try
		{
			return await SendAsync<TmdbMovieResponse>($"{endpoint}/{contentId}", query, cancellationToken);
		}
		catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
		{
			throw new TmdbTitleNotFoundException(ex);
		}
	}

	/// <summary>日本語のあらすじを優先し、空の場合は英語を取得する。</summary>
	internal async Task<string> GetMovieOverviewAsync(string contentId, ExternalContentType contentType,
		string? localizedOverview, CancellationToken cancellationToken)
	{
		var language = _options.Value.Language;
		var endpoint = contentType == ExternalContentType.Tv ? "tv" : "movie";
		async Task<string?> FetchOverviewAsync(string preferredLanguage) =>
			(await SendAsync<TmdbOverview>($"{endpoint}/{contentId}",
				new Dictionary<string, string?> { ["language"] = preferredLanguage }, cancellationToken)).Overview;

		var japanese = IsLanguage(language, "ja") ? localizedOverview : await FetchOverviewAsync("ja-JP");
		if (!string.IsNullOrWhiteSpace(japanese)) return japanese;
		var english = IsLanguage(language, "en") ? localizedOverview : await FetchOverviewAsync("en-US");
		return string.IsNullOrWhiteSpace(english) ? string.Empty : english;
	}

	private static bool IsLanguage(string? language, string code) =>
		string.Equals(language, code, StringComparison.OrdinalIgnoreCase) ||
		language?.StartsWith(code + "-", StringComparison.OrdinalIgnoreCase) == true;

	private sealed record TmdbOverview(string? Overview);

	/// <summary>
	/// 人物の詳細を取得する。
	/// </summary>
	public Task<TmdbPersonResponse> GetPersonAsync(int personId, CancellationToken cancellationToken)
	{
		var query = new Dictionary<string, string?>
		{
			["append_to_response"] = "images,external_ids",
			["language"] = _options.Value.Language
		};
		return SendAsync<TmdbPersonResponse>($"person/{personId}", query, cancellationToken);
	}

	/// <summary>
	/// 人物の翻訳一覧を取得する。
	/// </summary>
	public Task<TmdbPersonTranslationsResponse> GetPersonTranslationsAsync(int personId, CancellationToken cancellationToken)
	{
		return SendAsync<TmdbPersonTranslationsResponse>($"person/{personId}/translations", new Dictionary<string, string?>(), cancellationToken);
	}

    /// <summary>日本語題または原題と製作年が一致する映画の ID を取得する。</summary>
    public async Task<IReadOnlyList<long>> FindExactMoviesAsync(string title, int? year, CancellationToken ct)
    {
        static string Normalize(string value) => value.Normalize(NormalizationForm.FormKC).Trim();
        var expected = Normalize(title);
        var ids = new HashSet<long>();
        for (var page = 1; page <= 5; page++)
        {
            var response = await SendAsync<MovieSearchPage>("search/movie", new Dictionary<string, string?>
            {
                ["query"] = title, ["language"] = _options.Value.Language, ["page"] = page.ToString(CultureInfo.InvariantCulture),
                ["year"] = year?.ToString(CultureInfo.InvariantCulture)
            }, ct);
            foreach (var movie in response.Results)
            {
                if (movie.Id > 0 && (string.Equals(Normalize(movie.Title), expected, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Normalize(movie.OriginalTitle), expected, StringComparison.OrdinalIgnoreCase)))
                    ids.Add(movie.Id);
            }
            if (ids.Count > 1 || page >= response.TotalPages) return ids.ToArray();
        }
        throw new InvalidOperationException("TMDB で作品を一意に確認できませんでした。");
    }

    private sealed record MovieSearchPage([property: JsonPropertyName("total_pages")] int TotalPages, List<TmdbMovieResponse> Results);

	private async Task<TResponse> SendAsync<TResponse>(string relativePath, IReadOnlyDictionary<string, string?> query, CancellationToken cancellationToken)
	{
		var requestUri = BuildUri(relativePath, query);
		_logger.LogInformation("TMDB へリクエスト: {Path}", requestUri.AbsolutePath);
		using var response = await _httpClient.GetAsync(requestUri, cancellationToken);
		response.EnsureSuccessStatusCode();
		var payload = await response.Content.ReadFromJsonAsync<TResponse>(_jsonOptions, cancellationToken);
		if (payload is null)
		{
			throw new InvalidOperationException("TMDB から有効なレスポンスを取得できませんでした。");
		}

		return payload;
	}

	private Uri BuildUri(string relativePath, IReadOnlyDictionary<string, string?> query)
	{
		var baseAddress = _httpClient.BaseAddress ?? throw new InvalidOperationException("TMDB ベース URL が設定されていません。");
		var directory = new UriBuilder(baseAddress) { Path = baseAddress.AbsolutePath.TrimEnd('/') + "/" };
		var baseUri = new Uri(directory.Uri, relativePath);
		var queryPairs = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
		if (query is not null)
		{
			foreach (var pair in query)
			{
				if (!string.IsNullOrEmpty(pair.Value))
				{
					queryPairs[pair.Key] = pair.Value;
				}
			}
		}

		if (!string.IsNullOrWhiteSpace(_options.Value.ApiKey))
		{
			queryPairs["api_key"] = _options.Value.ApiKey;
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
