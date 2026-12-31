using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MovieCollector.Shared.DTOs;
using MovieRegister.MovieRegisterApi.Dto;

namespace MovieRegister.MovieRegisterApi;

/// <summary>
/// 内部カタログ API との通信クライアント。
/// </summary>
public sealed class MovieRegisterApiClient : IMovieRegisterApiClient
{
	private readonly HttpClient _httpClient;
	private readonly Action<HttpRequestMessage>? _configureMovieWrite;
	private readonly JsonSerializerOptions _jsonOptions;
	private const string Prefix = "/internal/v1/catalog/";

	/// <summary>
	/// <see cref="MovieRegisterApiClient"/> の新しいインスタンスを生成する。
	/// </summary>
	public MovieRegisterApiClient(HttpClient httpClient, Action<HttpRequestMessage>? configureMovieWrite = null)
	{
		_httpClient = httpClient;
		_configureMovieWrite = configureMovieWrite;
		_jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
		_jsonOptions.Converters.Add(new JsonStringEnumConverter());
	}

	/// <summary>
	/// ジャンル一覧を取得する。
	/// </summary>
	public async Task<IReadOnlyList<GenreDto>> GetGenresAsync(CancellationToken cancellationToken)
	{
		var result = await _httpClient.GetFromJsonAsync<List<GenreDto>>($"{Prefix}genres/search", _jsonOptions, cancellationToken);
		return result ?? [];
	}

	/// <summary>
	/// ジャンルを登録する。
	/// </summary>
	public async Task<GenreDto> CreateGenreAsync(string name, CancellationToken cancellationToken)
	{
		using var response = await _httpClient.PostAsJsonAsync($"{Prefix}genres", name, _jsonOptions, cancellationToken);
		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<GenreDto>(response, cancellationToken);
	}

	/// <summary>
	/// 複数のジャンルを一括登録する。
	/// </summary>
	public async Task<IReadOnlyList<GenreDto>> CreateGenresAsync(IEnumerable<string> names, CancellationToken cancellationToken)
	{
		using var response = await _httpClient.PostAsJsonAsync($"{Prefix}genres/bulk", names, _jsonOptions, cancellationToken);
		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<List<GenreDto>>(response, cancellationToken);
	}

	/// <summary>
	/// シリーズ一覧を取得する。
	/// </summary>
	public async Task<IReadOnlyList<SeriesDto>> GetSeriesAsync(CancellationToken cancellationToken)
	{
		var result = await _httpClient.GetFromJsonAsync<List<SeriesDto>>($"{Prefix}series", _jsonOptions, cancellationToken);
		return result ?? [];
	}

	/// <summary>
	/// シリーズを登録する。
	/// </summary>
	public async Task<SeriesDto> CreateSeriesAsync(SeriesDto dto, CancellationToken cancellationToken)
	{
		var payload = new { dto.Id, dto.Name, dto.PosterPath, dto.BackdropPath, dto.Description };
		using var response = await _httpClient.PostAsJsonAsync($"{Prefix}series", payload, _jsonOptions, cancellationToken);
		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<SeriesDto>(response, cancellationToken);
	}

	/// <summary>
	/// 人物を登録する。
	/// </summary>
	public async Task<PersonDetailDto> CreatePersonAsync(PersonRegisterDto dto, CancellationToken cancellationToken)
	{
		using var response = await _httpClient.PostAsJsonAsync($"{Prefix}persons", PersonPayload(dto), _jsonOptions, cancellationToken);
		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<PersonDetailDto>(response, cancellationToken);
	}

	/// <summary>
	/// 複数の人物を一括登録する。
	/// </summary>
	public async Task<IReadOnlyList<PersonDetailDto>> CreatePersonsAsync(IEnumerable<PersonRegisterDto> dtos, CancellationToken cancellationToken)
	{
		using var response = await _httpClient.PostAsJsonAsync($"{Prefix}persons/bulk", dtos.Select(PersonPayload), _jsonOptions, cancellationToken);
		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<List<PersonDetailDto>>(response, cancellationToken);
	}

	/// <summary>
	/// 人物を検索する。
	/// </summary>
	public async Task<PersonSummaryDto?> SearchPersonAsync(string personName, CancellationToken cancellationToken)
	{
		const int pageSize = 100;
		const int maxRequests = 3;

		for (var requestCount = 0; requestCount < maxRequests; requestCount++)
		{
			var skip = requestCount * pageSize;
			var result = await _httpClient.GetFromJsonAsync<PersonsListDto>(
				$"{Prefix}persons/search?query={Uri.EscapeDataString(personName)}&skip={skip}&take={pageSize}",
				_jsonOptions, cancellationToken);

			if (result is null || result.Results.Count == 0)
			{
				return null;
			}

			var match = result.Results.FirstOrDefault(v =>
				string.Equals(v.Name, personName, StringComparison.OrdinalIgnoreCase));
			if (match is not null)
			{
				return match;
			}

			// 全ページ検索済みかどうかを確認
			if (skip + pageSize >= result.TotalResults)
			{
				return null;
			}
		}

		return null;
	}

	/// <inheritdoc />
	public async Task<Dictionary<string, long>> GetPersonIdsByTmdbIdsAsync(IEnumerable<string> ids, CancellationToken cancellationToken)
	{
		var result = new Dictionary<string, long>(StringComparer.Ordinal);
		foreach (var batch in ids.Distinct().Chunk(100))
		{
			var query = Uri.EscapeDataString(string.Join(",", batch));
			var matches = await _httpClient.GetFromJsonAsync<Dictionary<string, long>>(
				$"{Prefix}persons/tmdb-ids?ids={query}", _jsonOptions, cancellationToken);
			foreach (var (id, personId) in matches ?? throw new InvalidOperationException("人物の照合結果が空です。"))
			{
				result[id] = personId;
			}
		}

		return result;
	}

	/// <inheritdoc />
	public async Task<long?> FindPersonIdWithoutTmdbIdAsync(string name, CancellationToken cancellationToken)
	{
		using var response = await _httpClient.GetAsync(
			$"{Prefix}persons/legacy-tmdb-person?name={Uri.EscapeDataString(name)}", cancellationToken);
		if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
		{
			return null;
		}

		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<long>(response, cancellationToken);
	}

    /// <summary>
    /// 映画を登録する。
    /// </summary>
	public Task<MovieDetailDto> CreateMovieAsync(MovieCreateDto dto, CancellationToken cancellationToken)
		=> CreateMovieAsync(dto, $"{Prefix}movies", cancellationToken);

	/// <inheritdoc />
	public Task<MovieDetailDto> CreateBroadcastMovieAsync(MovieCreateDto dto, CancellationToken cancellationToken)
		=> CreateMovieAsync(dto, $"{Prefix}movies?broadcastImport=true", cancellationToken);

	private async Task<MovieDetailDto> CreateMovieAsync(MovieCreateDto dto, string path, CancellationToken cancellationToken)
	{
		using var response = await SendMovieWriteAsync(HttpMethod.Post, path, dto, cancellationToken);
		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<MovieDetailDto>(response, cancellationToken);
	}

	/// <summary>
	/// 映画データをアップデートする。画像データは更新しない。
	/// </summary>
	public Task<MovieDetailDto> UpdateMovieAsync(long id, MovieUpdateRequestDto dto, CancellationToken cancellationToken)
		=> UpdateMovieAsync($"{Prefix}movies/{id}", dto, cancellationToken);

	/// <inheritdoc />
	public Task<MovieDetailDto> FillMissingMovieAsync(long id, MovieUpdateRequestDto dto, CancellationToken cancellationToken)
		=> UpdateMovieAsync($"{Prefix}movies/{id}?fillMissing=true", dto, cancellationToken);

	private async Task<MovieDetailDto> UpdateMovieAsync(string path, MovieUpdateRequestDto dto, CancellationToken cancellationToken)
	{
		using var response = await SendMovieWriteAsync(HttpMethod.Put, path, dto, cancellationToken);
		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<MovieDetailDto>(response, cancellationToken);
	}

	private async Task<HttpResponseMessage> SendMovieWriteAsync<T>(HttpMethod method, string path, T dto, CancellationToken ct)
	{
		using var request = new HttpRequestMessage(method, path) { Content = JsonContent.Create(dto, options: _jsonOptions) };
		_configureMovieWrite?.Invoke(request);
		return await _httpClient.SendAsync(request, ct);
	}

	/// <summary>
	/// 制作会社一覧を取得する。
	/// </summary>
	public async Task<IReadOnlyList<ProductionCompanyDto>> GetProductionCompaniesAsync(CancellationToken cancellationToken)
	{
		var result = await _httpClient.GetFromJsonAsync<List<ProductionCompanyDto>>($"{Prefix}production-companies", _jsonOptions, cancellationToken);
		return result ?? [];
	}

	/// <summary>
	/// 制作会社を登録する。
	/// </summary>
	public async Task<ProductionCompanyDto> CreateProductionCompanyAsync(string name, CancellationToken cancellationToken)
	{
		using var response = await _httpClient.PostAsJsonAsync($"{Prefix}production-companies", name, _jsonOptions, cancellationToken);
		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<ProductionCompanyDto>(response, cancellationToken);
	}

	/// <summary>
	/// 複数の制作会社を一括登録する。
	/// </summary>
	public async Task<IReadOnlyList<ProductionCompanyDto>> CreateProductionCompaniesAsync(IEnumerable<string> names, CancellationToken cancellationToken)
	{
		using var response = await _httpClient.PostAsJsonAsync($"{Prefix}production-companies/bulk", names, _jsonOptions, cancellationToken);
		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<List<ProductionCompanyDto>>(response, cancellationToken);
	}

	/// <summary>
	/// 外部プロバイダー ID で映画を検索する。見つからない場合は null を返す。
	/// </summary>
	public async Task<MovieDetailDto?> GetMovieByExternalIdAsync(string provider, string externalId, CancellationToken cancellationToken)
	{
		using var response = await _httpClient.GetAsync($"{Prefix}movies/external/{Uri.EscapeDataString(provider)}/{Uri.EscapeDataString(externalId)}", cancellationToken);
		if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
		{
			return null;
		}
		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<MovieDetailDto>(response, cancellationToken);
	}

	/// <summary>
	/// 映画 ID で映画詳細を取得する。見つからない場合は null を返す。
	/// </summary>
	public async Task<MovieDetailDto?> GetMovieByIdAsync(long id, CancellationToken cancellationToken)
	{
		using var response = await _httpClient.GetAsync($"{Prefix}movies/{id}", cancellationToken);
		if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
		{
			return null;
		}
		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<MovieDetailDto>(response, cancellationToken);
	}

	/// <summary>
	/// タイトルで映画を検索する。
	/// </summary>
	public async Task<MoviesList> SearchMoviesByTitleAsync(string title, CancellationToken cancellationToken)
	{
        var result = await _httpClient.GetFromJsonAsync<MoviesList>($"{Prefix}movies/search?query={Uri.EscapeDataString(title)}", _jsonOptions, cancellationToken);
		return result ?? new MoviesList();
	}

	/// <summary>
	/// 映画に画像ファイルをアップロードする。
	/// </summary>
	public Task UploadMovieImageAsync(long movieId, byte[] content, string fileName, string contentType, CancellationToken cancellationToken)
		=> UploadImageAsync($"{Prefix}movies/{movieId}/images", content, fileName, contentType, cancellationToken);

	/// <summary>
	/// 人物に画像ファイルをアップロードする。
	/// </summary>
	public Task UploadPersonImageAsync(long personId, byte[] content, string fileName, string contentType, CancellationToken cancellationToken)
		=> UploadImageAsync($"{Prefix}persons/{personId}/images", content, fileName, contentType, cancellationToken);

	/// <summary>
	/// 指定したエンドポイントに画像を multipart/form-data でアップロードする。
	/// </summary>
	private async Task UploadImageAsync(string requestUri, byte[] content, string fileName, string contentType, CancellationToken cancellationToken)
	{
		using var form = new MultipartFormDataContent();
		var fileContent = new ByteArrayContent(content);
		fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
		form.Add(fileContent, "file", fileName);

		using var response = await _httpClient.PostAsync(requestUri, form, cancellationToken);
		response.EnsureSuccessStatusCode();
	}

	/// <summary>
	/// タグ一覧を取得する。
	/// </summary>
	public async Task<IReadOnlyList<TagDto>> GetTagsAsync(CancellationToken cancellationToken)
	{
		var result = await _httpClient.GetFromJsonAsync<List<TagDto>>($"{Prefix}tags", _jsonOptions, cancellationToken);
		return result ?? [];
	}

	/// <summary>
	/// タグを登録する。
	/// </summary>
	public async Task<TagDto> CreateTagAsync(string name, CancellationToken cancellationToken)
	{
		using var response = await _httpClient.PostAsJsonAsync($"{Prefix}tags", name, _jsonOptions, cancellationToken);
		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<TagDto>(response, cancellationToken);
	}

	/// <summary>
	/// 複数のタグを一括登録する。
	/// </summary>
	public async Task<IReadOnlyList<TagDto>> CreateTagsAsync(IEnumerable<string> names, CancellationToken cancellationToken)
	{
		using var response = await _httpClient.PostAsJsonAsync($"{Prefix}tags/bulk", names, _jsonOptions, cancellationToken);
		response.EnsureSuccessStatusCode();
		return await EnsureContentAsync<List<TagDto>>(response, cancellationToken);
	}

	private static object PersonPayload(PersonRegisterDto dto) => new
	{
		dto.Name, Gender = dto.Gender ?? Gender.Unknown, dto.EnglishName, dto.Birthday, dto.DeathDate,
		Biography = dto.Biography ?? string.Empty, dto.ImageUrls, dto.ExternalIds
	};

	private async Task<T> EnsureContentAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
	{
		var content = await response.Content.ReadFromJsonAsync<T>(_jsonOptions, cancellationToken);
		if (content is null)
		{
			throw new InvalidOperationException("API から有効なレスポンスを取得できませんでした。");
		}

		return content;
	}
}
