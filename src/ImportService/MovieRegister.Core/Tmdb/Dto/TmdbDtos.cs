using System.Text.Json.Serialization;

namespace MovieRegister.Tmdb.Dto;

/// <summary>
/// TMDB 映画レスポンス。
/// </summary>
public sealed class TmdbMovieResponse
{
	[JsonPropertyName("id")]
	public int Id { get; set; }

	[JsonPropertyName("original_title")]
	public string OriginalTitle { get; set; } = string.Empty;

	[JsonPropertyName("title")]
	public string Title { get; set; } = string.Empty;

	[JsonPropertyName("original_name")]
	public string OriginalName { get; set; } = string.Empty;

	[JsonPropertyName("name")]
	public string Name { get; set; } = string.Empty;

	[JsonPropertyName("overview")]
	public string Overview { get; set; } = string.Empty;

	[JsonPropertyName("release_date")]
	public string? ReleaseDate { get; set; }

	[JsonPropertyName("first_air_date")]
	public string? FirstAirDate { get; set; }

	[JsonPropertyName("runtime")]
	public int? Runtime { get; set; }

	[JsonPropertyName("episode_run_time")]
	public List<int> EpisodeRunTimes { get; set; } = new();

	[JsonPropertyName("number_of_episodes")]
	public int? NumberOfEpisodes { get; set; }

	[JsonPropertyName("genres")]
	public List<TmdbGenre> Genres { get; set; } = new();

	[JsonPropertyName("production_countries")]
	public List<TmdbCountry> ProductionCountries { get; set; } = new();

	[JsonPropertyName("origin_country")]
	public List<string> OriginCountries { get; set; } = new();

	[JsonPropertyName("spoken_languages")]
	public List<TmdbLanguage> SpokenLanguages { get; set; } = new();

	[JsonPropertyName("belongs_to_collection")]
	public TmdbCollection? Collection { get; set; }

	[JsonPropertyName("credits")]
	public TmdbCredits? Credits { get; set; }

	[JsonPropertyName("images")]
	public TmdbImages? Images { get; set; }

	[JsonPropertyName("external_ids")]
	public TmdbMovieExternalIds? ExternalIds { get; set; }

	[JsonPropertyName("production_companies")]
	public List<TmdbProductionCompany> ProductionCompanies { get; set; } = new();
}

/// <summary>
/// TMDB ジャンル。
/// </summary>
public sealed class TmdbGenre
{
	[JsonPropertyName("id")]
	public int Id { get; set; }

	[JsonPropertyName("name")]
	public string Name { get; set; } = string.Empty;
}

/// <summary>
/// TMDB 国。
/// </summary>
public sealed class TmdbCountry
{
	[JsonPropertyName("iso_3166_1")]
	public string IsoCode { get; set; } = string.Empty;

	[JsonPropertyName("name")]
	public string Name { get; set; } = string.Empty;
}

/// <summary>
/// TMDB 言語。
/// </summary>
public sealed class TmdbLanguage
{
	[JsonPropertyName("iso_639_1")]
	public string IsoCode { get; set; } = string.Empty;

	[JsonPropertyName("name")]
	public string Name { get; set; } = string.Empty;
}

/// <summary>
/// TMDB コレクション。
/// </summary>
public sealed class TmdbCollection
{
	[JsonPropertyName("id")]
	public int Id { get; set; }

	[JsonPropertyName("name")]
	public string Name { get; set; } = string.Empty;

	[JsonPropertyName("poster_path")]
	public string? PosterPath { get; set; }
}

/// <summary>
/// TMDB クレジット。
/// </summary>
public sealed class TmdbCredits
{
	[JsonPropertyName("cast")]
	public List<TmdbCastMember> Cast { get; set; } = new();

	[JsonPropertyName("crew")]
	public List<TmdbCrewMember> Crew { get; set; } = new();
}

/// <summary>
/// TMDB キャスト。
/// </summary>
public sealed class TmdbCastMember
{
	[JsonPropertyName("id")]
	public int Id { get; set; }

	[JsonPropertyName("name")]
	public string Name { get; set; } = string.Empty;

	[JsonPropertyName("character")]
	public string? Character { get; set; }

	[JsonPropertyName("gender")]
	public int? Gender { get; set; }
}

/// <summary>
/// TMDB クルー。
/// </summary>
public sealed class TmdbCrewMember
{
	[JsonPropertyName("id")]
	public int Id { get; set; }

	[JsonPropertyName("name")]
	public string Name { get; set; } = string.Empty;

	[JsonPropertyName("job")]
	public string Job { get; set; } = string.Empty;

	[JsonPropertyName("gender")]
	public int? Gender { get; set; }
}

/// <summary>
/// TMDB 画像。
/// </summary>
public sealed class TmdbImages
{
	[JsonPropertyName("backdrops")]
	public List<TmdbImage> Backdrops { get; set; } = new();

	[JsonPropertyName("posters")]
	public List<TmdbImage> Posters { get; set; } = new();
}

/// <summary>
/// TMDB 画像要素。
/// </summary>
public sealed class TmdbImage
{
	[JsonPropertyName("file_path")]
	public string? FilePath { get; set; }

	[JsonPropertyName("vote_average")]
	public double VoteAverage { get; set; }
}

/// <summary>
/// TMDB 映画外部 ID。
/// </summary>
public sealed class TmdbMovieExternalIds
{
	[JsonPropertyName("imdb_id")]
	public string? ImdbId { get; set; }

	[JsonPropertyName("wikidata_id")]
	public string? WikidataId { get; set; }
}

/// <summary>
/// TMDB 制作会社。
/// </summary>
public sealed class TmdbProductionCompany
{
	[JsonPropertyName("id")]
	public int Id { get; set; }

	[JsonPropertyName("name")]
	public string Name { get; set; } = string.Empty;
}

/// <summary>
/// TMDB 人物。
/// </summary>
public sealed class TmdbPersonResponse
{
	[JsonPropertyName("id")]
	public int Id { get; set; }

	[JsonPropertyName("name")]
	public string Name { get; set; } = string.Empty;

	[JsonPropertyName("also_known_as")]
	public List<string> AlsoKnownAs { get; set; } = new();

	[JsonPropertyName("gender")]
	public int? Gender { get; set; }

	[JsonPropertyName("birthday")]
	public string? Birthday { get; set; }

	[JsonPropertyName("deathday")]
	public string? Deathday { get; set; }

	[JsonPropertyName("biography")]
	public string? Biography { get; set; }

	[JsonPropertyName("place_of_birth")]
	public string? PlaceOfBirth { get; set; }

	[JsonPropertyName("profile_path")]
	public string? ProfilePath { get; set; }

	[JsonPropertyName("images")]
	public TmdbPersonImages? Images { get; set; }

	[JsonPropertyName("external_ids")]
	public TmdbPersonExternalIds? ExternalIds { get; set; }
}

/// <summary>
/// TMDB 人物画像。
/// </summary>
public sealed class TmdbPersonImages
{
	[JsonPropertyName("profiles")]
	public List<TmdbProfileImage> Profiles { get; set; } = new();
}

/// <summary>
/// TMDB プロフィール画像。
/// </summary>
public sealed class TmdbProfileImage
{
	[JsonPropertyName("file_path")]
	public string? FilePath { get; set; }
}

/// <summary>
/// TMDB 人物外部 ID。
/// </summary>
public sealed class TmdbPersonExternalIds
{
	[JsonPropertyName("imdb_id")]
	public string? ImdbId { get; set; }

	[JsonPropertyName("wikidata_id")]
	public string? WikidataId { get; set; }
}

/// <summary>
/// TMDB 人物翻訳レスポンス。
/// </summary>
public sealed class TmdbPersonTranslationsResponse
{
	[JsonPropertyName("id")]
	public int Id { get; set; }

	[JsonPropertyName("translations")]
	public List<TmdbPersonTranslation> Translations { get; set; } = new();
}

/// <summary>
/// TMDB 人物翻訳エントリー。
/// </summary>
public sealed class TmdbPersonTranslation
{
	[JsonPropertyName("iso_3166_1")]
	public string Iso31661 { get; set; } = string.Empty;

	[JsonPropertyName("iso_639_1")]
	public string Iso6391 { get; set; } = string.Empty;

	[JsonPropertyName("data")]
	public TmdbPersonTranslationData Data { get; set; } = new();
}

/// <summary>
/// TMDB 人物翻訳データ。
/// </summary>
public sealed class TmdbPersonTranslationData
{
	[JsonPropertyName("name")]
	public string Name { get; set; } = string.Empty;
}
