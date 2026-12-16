using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MovieRegister.Domain;
using MovieRegister.Options;
using MovieRegister.Services;
using MovieRegister.Tmdb.Dto;

namespace MovieRegister.Tmdb;

/// <summary>
/// TMDB から映画情報を取得するプロバイダー。
/// </summary>
public sealed class TmdbMovieDataProvider : IExternalMovieDataProvider
{
	private static readonly Dictionary<string, CreditRole> CrewRoleMap = new(StringComparer.OrdinalIgnoreCase)
	{
		["Director"] = CreditRole.Director,
		["Producer"] = CreditRole.Producer,
		["Executive Producer"] = CreditRole.Producer,
		["Screenplay"] = CreditRole.Writer,
		["Writer"] = CreditRole.Writer,
		["Story"] = CreditRole.Writer,
		["Cinematography"] = CreditRole.Cinematographer,
		["Director of Photography"] = CreditRole.Cinematographer,
		["Editor"] = CreditRole.Editor,
		["Film Editor"] = CreditRole.Editor
	};

	private readonly TmdbApiClient _client;
	private readonly IOptions<TmdbOptions> _options;
	private readonly ILogger<TmdbMovieDataProvider> _logger;

	/// <inheritdoc />
	public ExternalProvider Provider => ExternalProvider.Tmdb;

	/// <summary>
	/// <see cref="TmdbMovieDataProvider"/> の新しいインスタンスを生成する。
	/// </summary>
	public TmdbMovieDataProvider(TmdbApiClient client, IOptions<TmdbOptions> options, ILogger<TmdbMovieDataProvider> logger)
	{
		_client = client;
		_options = options;
		_logger = logger;
	}

	/// <inheritdoc />
	public async Task<MovieAggregate> GetMovieAsync(string externalMovieId, CancellationToken cancellationToken, ExternalContentType contentType = ExternalContentType.Movie)
	{
		var movie = await GetMovieMetadataAsync(externalMovieId, cancellationToken, contentType);
		var persons = await GetPersonDetailsAsync(movie.Credits.Select(credit => credit.Person), cancellationToken);
		return new MovieAggregate(movie, await AddEnglishNamesAsync(persons, cancellationToken));
	}

	/// <summary>映画とクレジットの情報を取得する。</summary>
	internal async Task<MovieMetadata> GetMovieMetadataAsync(string externalMovieId, CancellationToken cancellationToken, ExternalContentType contentType)
	{
		var movieResponse = await _client.GetMovieAsync(externalMovieId, cancellationToken, contentType);
		movieResponse.Overview = await _client.GetMovieOverviewAsync(externalMovieId, contentType, movieResponse.Overview, cancellationToken);
		var maxPeople = Math.Max(1, _options.Value.MaxPeople);
		var credits = movieResponse.Credits;
		var selectedCast = SelectCast(credits?.Cast, maxPeople);
		var selectedCrew = SelectCrew(credits?.Crew, maxPeople);

		var castCredits = selectedCast
			.Select(c => new MovieCreditMetadata(new PersonKey(ExternalProvider.Tmdb, c.Id.ToString(CultureInfo.InvariantCulture)), CreditRole.Cast, c.Character));

		var crewCredits = selectedCrew
			.Select(c => new MovieCreditMetadata(new PersonKey(ExternalProvider.Tmdb, c.Id.ToString(CultureInfo.InvariantCulture)), CrewRoleMap[c.Job], null));

		return MapMovie(movieResponse, castCredits.Concat(crewCredits).ToList(), contentType);
	}

	/// <summary>指定した人物の詳細を取得する。</summary>
	internal async Task<PersonMetadata[]> GetPersonDetailsAsync(IEnumerable<PersonKey> people, CancellationToken cancellationToken)
	{
		var keys = people.ToHashSet();
		var tasks = keys.Select(person => _client.GetPersonAsync(
			int.Parse(person.ExternalId, CultureInfo.InvariantCulture), cancellationToken));
		var details = await Task.WhenAll(tasks);
		return details.Select(MapPerson).Where(person => keys.Contains(person.Key)).ToArray();
	}

	/// <summary>新規登録に使う人物情報に英語名を付加する。</summary>
	internal Task<PersonMetadata[]> AddEnglishNamesAsync(IEnumerable<PersonMetadata> people, CancellationToken cancellationToken)
		=> Task.WhenAll(people.Select(person => AddEnglishNameAsync(person, cancellationToken)));

	private static List<TmdbCastMember> SelectCast(IEnumerable<TmdbCastMember>? cast, int max)
	{
		if (cast is null)
		{
			return new List<TmdbCastMember>();
		}

		return cast
			.Where(c => c.Id > 0)
			.Take(Math.Max(0, max))
			.ToList();
	}

	private static List<TmdbCrewMember> SelectCrew(IEnumerable<TmdbCrewMember>? crew, int remainingSlots)
	{
		if (crew is null || remainingSlots <= 0)
		{
			return new List<TmdbCrewMember>();
		}

		return crew
			.Where(c => c.Id > 0 && CrewRoleMap.ContainsKey(c.Job))
			.Take(Math.Max(0, remainingSlots))
			.ToList();
	}

	private MovieMetadata MapMovie(TmdbMovieResponse response, IReadOnlyCollection<MovieCreditMetadata> credits, ExternalContentType contentType)
	{
		var countries = response.ProductionCountries
			.Where(c => !string.IsNullOrWhiteSpace(c.IsoCode))
			.Select(c => new CountryMetadata(c.IsoCode, string.IsNullOrWhiteSpace(c.Name) ? c.IsoCode : c.Name))
			.ToArray();
		if (countries.Length == 0 && response.OriginCountries.Count > 0)
		{
			countries = response.OriginCountries
				.Where(c => !string.IsNullOrWhiteSpace(c))
				.Select(c => new CountryMetadata(c, c))
				.ToArray();
		}

		var languages = response.SpokenLanguages
			.Where(l => !string.IsNullOrWhiteSpace(l.IsoCode))
			.Select(l => new LanguageMetadata(l.IsoCode, string.IsNullOrWhiteSpace(l.Name) ? l.IsoCode : l.Name))
			.ToArray();

		var genres = response.Genres
			.Select(g => new GenreMetadata(g.Name))
			.ToArray();

		var productionCompanies = response.ProductionCompanies
			.Where(p => !string.IsNullOrWhiteSpace(p.Name))
			.Select(p => new ProductionCompanyMetadata(p.Name))
			.ToArray();

		var images = BuildImages(response.Images);
		var externalIds = BuildMovieExternalIds(response, contentType);
		var seriesPoster = response.Collection?.PosterPath is { Length: > 0 } poster
			? BuildImageUrl(_options.Value.ImageBaseUrl, poster)
			: null;
		var originalTitle = contentType == ExternalContentType.Tv
			? (string.IsNullOrWhiteSpace(response.OriginalName) ? response.OriginalTitle : response.OriginalName)
			: (string.IsNullOrWhiteSpace(response.OriginalTitle) ? response.OriginalName : response.OriginalTitle);
		var localizedTitle = contentType == ExternalContentType.Tv
			? (string.IsNullOrWhiteSpace(response.Name) ? response.Title : response.Name)
			: (string.IsNullOrWhiteSpace(response.Title) ? response.Name : response.Title);
		var releasedDate = contentType == ExternalContentType.Tv
			? (string.IsNullOrWhiteSpace(response.FirstAirDate) ? response.ReleaseDate : response.FirstAirDate)
			: (string.IsNullOrWhiteSpace(response.ReleaseDate) ? response.FirstAirDate : response.ReleaseDate);

		// 映画は runtime（分）、TV は 1話あたりの分（episode_run_time のうち 0 より大きい最初の値）× 総エピソード数で全話合計を算出する
		int? runtime;
		if (contentType == ExternalContentType.Tv)
		{
			var perEpisode = response.EpisodeRunTimes.FirstOrDefault(r => r > 0);
			var episodeCount = response.NumberOfEpisodes ?? 0;
			runtime = perEpisode > 0 && episodeCount > 0 ? perEpisode * episodeCount : (int?)null;
		}
		else
		{
			runtime = response.Runtime is > 0 ? response.Runtime : null;
		}

		return new MovieMetadata(
			originalTitle,
			localizedTitle,
			string.IsNullOrWhiteSpace(response.Overview) ? "" : response.Overview,
			ParseDateOnly(releasedDate),
			countries,
			languages,
			genres,
			credits,
			response.Collection?.Name,
			seriesPoster,
			images,
			externalIds,
			productionCompanies,
			runtime);
	}

	private IReadOnlyCollection<ImageMetadata> BuildImages(TmdbImages? images)
	{
		if (images is null)
		{
			return Array.Empty<ImageMetadata>();
		}

		var baseUrl = _options.Value.ImageBaseUrl;
		var posterImages = images.Posters
			.Where(p => !string.IsNullOrWhiteSpace(p.FilePath))
			.Take(5)
			.Select(p => new ImageMetadata(BuildImageUrl(baseUrl, p.FilePath!), "poster"));

		var backdropImages = images.Backdrops
			.Where(p => !string.IsNullOrWhiteSpace(p.FilePath))
			.Take(5)
			.Select(p => new ImageMetadata(BuildImageUrl(baseUrl, p.FilePath!), "backdrop"));

		return posterImages.Concat(backdropImages).ToArray();
	}

	private static IReadOnlyCollection<ExternalIdMetadata> BuildMovieExternalIds(TmdbMovieResponse response, ExternalContentType contentType)
	{
		var contentPath = contentType == ExternalContentType.Tv ? "tv" : "movie";
		var ids = new List<ExternalIdMetadata>
		{
			new(ExternalProvider.Tmdb, response.Id.ToString(CultureInfo.InvariantCulture), $"https://www.themoviedb.org/{contentPath}/{response.Id}")
		};

		if (!string.IsNullOrWhiteSpace(response.ExternalIds?.ImdbId))
		{
			ids.Add(new ExternalIdMetadata(ExternalProvider.Imdb, response.ExternalIds.ImdbId, $"https://www.imdb.com/title/{response.ExternalIds.ImdbId}"));
		}

		// Wikidata ID があれば登録時点で紐づけておく。ここで取得できなかった分は
		// CatalogServce.API 側の定期取り込みが IMDb ID から解決する
		if (!string.IsNullOrWhiteSpace(response.ExternalIds?.WikidataId))
		{
			ids.Add(new ExternalIdMetadata(ExternalProvider.Wikidata, response.ExternalIds.WikidataId, $"https://www.wikidata.org/wiki/{response.ExternalIds.WikidataId}"));
		}

		return ids;
	}

	private PersonMetadata MapPerson(TmdbPersonResponse response)
	{
		var personKey = new PersonKey(ExternalProvider.Tmdb, response.Id.ToString(CultureInfo.InvariantCulture));
		return new PersonMetadata(
			personKey,
			response.Name,
			null,
			MapGender(response.Gender),
			ParseDateOnly(response.Birthday),
			ParseDateOnly(response.Deathday),
			string.IsNullOrWhiteSpace(response.Biography) ? null : response.Biography,
			BuildPersonImages(response),
			BuildPersonExternalIds(response));
	}

	private async Task<PersonMetadata> AddEnglishNameAsync(PersonMetadata person, CancellationToken cancellationToken)
	{
		var personId = int.Parse(person.Key.ExternalId, CultureInfo.InvariantCulture);
		try
		{
			var translations = await _client.GetPersonTranslationsAsync(personId, cancellationToken);
			var englishName = translations.Translations
				.FirstOrDefault(t => t.Iso31661.Equals("US", StringComparison.OrdinalIgnoreCase))?.Data.Name;
			return string.IsNullOrEmpty(englishName) ? person : person with { EnglishName = englishName };
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogWarning(ex, "人物 {PersonId} の翻訳情報の取得に失敗しました。", personId);
			return person;
		}
	}

	private IReadOnlyCollection<ImageMetadata> BuildPersonImages(TmdbPersonResponse response)
	{
		var baseUrl = _options.Value.ImageBaseUrl;
		var images = new List<ImageMetadata>();
		if (!string.IsNullOrWhiteSpace(response.ProfilePath))
		{
			images.Add(new ImageMetadata(BuildImageUrl(baseUrl, response.ProfilePath), "profile"));
		}

		if (response.Images?.Profiles is { Count: > 0 })
		{
			images.AddRange(response.Images.Profiles
				.Where(p => !string.IsNullOrWhiteSpace(p.FilePath))
				.Take(3)
				.Select(p => new ImageMetadata(BuildImageUrl(baseUrl, p.FilePath!), "profile")));
		}

		return images;
	}

	private static IReadOnlyCollection<ExternalIdMetadata> BuildPersonExternalIds(TmdbPersonResponse response)
	{
		var ids = new List<ExternalIdMetadata>
		{
			new(ExternalProvider.Tmdb, response.Id.ToString(CultureInfo.InvariantCulture), $"https://www.themoviedb.org/person/{response.Id}")
		};

		if (!string.IsNullOrWhiteSpace(response.ExternalIds?.ImdbId))
		{
			ids.Add(new ExternalIdMetadata(ExternalProvider.Imdb, response.ExternalIds.ImdbId, $"https://www.imdb.com/name/{response.ExternalIds.ImdbId}"));
		}

		// Wikidata ID があれば登録時点で紐づけておく。ここで取得できなかった分は
		// CatalogServce.API 側の定期取り込みが IMDb ID から解決する
		if (!string.IsNullOrWhiteSpace(response.ExternalIds?.WikidataId))
		{
			ids.Add(new ExternalIdMetadata(ExternalProvider.Wikidata, response.ExternalIds.WikidataId, $"https://www.wikidata.org/wiki/{response.ExternalIds.WikidataId}"));
		}

		return ids;
	}

	private static DateOnly? ParseDateOnly(string? value)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return null;
		}

		return DateOnly.TryParse(value, out var date) ? date : null;
	}

	private static Gender? MapGender(int? genderValue) => genderValue switch
	{
		1 => Gender.Woman,
		2 => Gender.Man,
		_ => Gender.Unknown
	};

	private static string BuildImageUrl(string baseUrl, string path)
	{
		if (string.IsNullOrWhiteSpace(baseUrl))
		{
			return path;
		}

		return baseUrl.EndsWith('/') ? baseUrl + path.TrimStart('/') : baseUrl + path;
	}
}
