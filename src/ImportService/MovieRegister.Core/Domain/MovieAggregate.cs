namespace MovieRegister.Domain;

/// <summary>
/// 映画登録に必要な集約データ。
/// </summary>
/// <param name="Movie">映画メタデータ。</param>
/// <param name="Persons">人物メタデータ。</param>
public sealed record MovieAggregate(MovieMetadata Movie, IReadOnlyCollection<PersonMetadata> Persons);

/// <summary>
/// 映画のメタデータ。
/// </summary>
/// <param name="OriginalTitle">原題。</param>
/// <param name="LocalizedTitle">ローカライズ済みタイトル。</param>
/// <param name="Overview">概要。</param>
/// <param name="ReleasedDate">公開日。</param>
/// <param name="Countries">製作国。</param>
/// <param name="Languages">利用言語。</param>
/// <param name="Genres">ジャンル。</param>
/// <param name="Credits">クレジット。</param>
/// <param name="SeriesName">シリーズ名。</param>
/// <param name="SeriesPosterPath">シリーズのポスター。</param>
/// <param name="Images">画像。</param>
/// <param name="ExternalIds">外部 ID。</param>
/// <param name="ProductionCompanies">制作会社。</param>
/// <param name="Runtime">上映時間（分）。</param>
public sealed record MovieMetadata(
	string OriginalTitle,
	string LocalizedTitle,
	string Overview,
	DateOnly? ReleasedDate,
	IReadOnlyCollection<CountryMetadata> Countries,
	IReadOnlyCollection<LanguageMetadata> Languages,
	IReadOnlyCollection<GenreMetadata> Genres,
	IReadOnlyCollection<MovieCreditMetadata> Credits,
	string? SeriesName,
	string? SeriesPosterPath,
	IReadOnlyCollection<ImageMetadata> Images,
	IReadOnlyCollection<ExternalIdMetadata> ExternalIds,
	IReadOnlyCollection<ProductionCompanyMetadata> ProductionCompanies,
	int? Runtime = null);

/// <summary>
/// 国情報。
/// </summary>
/// <param name="IsoCode">ISO コード。</param>
/// <param name="Name">国名。</param>
public sealed record CountryMetadata(string IsoCode, string Name);

/// <summary>
/// 言語情報。
/// </summary>
/// <param name="IsoCode">ISO 639-1 コード。</param>
/// <param name="Name">言語名。</param>
public sealed record LanguageMetadata(string IsoCode, string Name);

/// <summary>
/// ジャンル情報。
/// </summary>
/// <param name="Name">ジャンル名。</param>
public sealed record GenreMetadata(string Name);

/// <summary>
/// 制作会社情報。
/// </summary>
/// <param name="Name">制作会社名。</param>
public sealed record ProductionCompanyMetadata(string Name);

/// <summary>
/// 画像情報。
/// </summary>
/// <param name="Path">画像パス。</param>
/// <param name="Description">説明。</param>
public sealed record ImageMetadata(string Path, string? Description);

/// <summary>
/// 外部 ID 情報。
/// </summary>
/// <param name="Provider">外部サービス。</param>
/// <param name="ExternalId">外部 ID。</param>
/// <param name="Url">参照 URL。</param>
public sealed record ExternalIdMetadata(ExternalProvider Provider, string ExternalId, string? Url);

/// <summary>
/// 人物キー。
/// </summary>
/// <param name="Provider">外部サービス。</param>
/// <param name="ExternalId">外部 ID。</param>
public readonly record struct PersonKey(ExternalProvider Provider, string ExternalId);

/// <summary>
/// クレジット情報。
/// </summary>
/// <param name="Person">人物キー。</param>
/// <param name="Role">役割。</param>
/// <param name="CharacterName">役名。</param>
public sealed record MovieCreditMetadata(PersonKey Person, CreditRole Role, string? CharacterName);

/// <summary>
/// 人物メタデータ。
/// </summary>
/// <param name="Key">人物キー。</param>
/// <param name="Name">名前（翻訳名）。</param>
/// <param name="EnglishName">英語名。</param>
/// <param name="Gender">性別。</param>
/// <param name="Birthday">誕生日。</param>
/// <param name="DeathDate">死亡日。</param>
/// <param name="Biography">説明。</param>
/// <param name="Images">画像。</param>
/// <param name="ExternalIds">外部 ID。</param>
public sealed record PersonMetadata(
	PersonKey Key,
	string Name,
	string? EnglishName,
	Gender? Gender,
	DateOnly? Birthday,
	DateOnly? DeathDate,
	string? Biography,
	IReadOnlyCollection<ImageMetadata> Images,
	IReadOnlyCollection<ExternalIdMetadata> ExternalIds);
