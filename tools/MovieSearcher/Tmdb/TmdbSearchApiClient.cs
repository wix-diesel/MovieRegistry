using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MovieSearcher.Tmdb.Dto;

namespace MovieSearcher.Tmdb;

/// <summary>
/// TMDB 映画検索 API クライアント。
/// </summary>
public sealed class TmdbSearchApiClient : ITmdbSearchApiClient
{
	private readonly HttpClient _httpClient;
	private readonly IOptions<TmdbOptions> _options;
	private readonly ILogger<TmdbSearchApiClient> _logger;
	private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web);

	/// <summary>
	/// <see cref="TmdbSearchApiClient"/> の新しいインスタンスを生成する。
	/// </summary>
	public TmdbSearchApiClient(HttpClient httpClient, IOptions<TmdbOptions> options, ILogger<TmdbSearchApiClient> logger)
	{
		_httpClient = httpClient;
		_options = options;
		_logger = logger;
	}

	/// <summary>
	/// 映画タイトルで検索する。
	/// </summary>
	/// <param name="title">検索する映画タイトル。</param>
	/// <param name="cancellationToken">キャンセル トークン。</param>
	/// <returns>検索結果。</returns>
	public Task<TmdbSearchResponse> SearchMovieAsync(string title, CancellationToken cancellationToken)
	{
		var query = new Dictionary<string, string?>
		{
			["query"] = title,
			["language"] = _options.Value.Language
		};
		return SendAsync<TmdbSearchResponse>("search/movie", query, cancellationToken);
	}

	private async Task<TResponse> SendAsync<TResponse>(string relativePath, IReadOnlyDictionary<string, string?> query, CancellationToken cancellationToken)
	{
		var requestUri = TmdbUriHelper.BuildUri(
			_httpClient.BaseAddress ?? throw new InvalidOperationException("TMDB ベース URL が設定されていません。"),
			_options.Value.ApiKey,
			relativePath,
			query);
		// api_key がログに残らないよう、パス部分のみをログ出力する
		_logger.LogInformation("TMDB へリクエスト: {Uri}", requestUri.GetLeftPart(UriPartial.Path));
		using var response = await _httpClient.GetAsync(requestUri, cancellationToken);
		response.EnsureSuccessStatusCode();
		var payload = await response.Content.ReadFromJsonAsync<TResponse>(_jsonOptions, cancellationToken);
		if (payload is null)
		{
			throw new InvalidOperationException("TMDB から有効なレスポンスを取得できませんでした。");
		}

		return payload;
	}
}
