using System.Text.Json.Serialization;

namespace MovieRegister.MovieRegisterApi.Dto;

/// <summary>
/// JSON ファイルからの映画インポート DTO。
/// ジャンル・タグ・制作会社・シリーズ・人物は ID ではなく名前で指定する。
/// </summary>
public sealed class MovieImportDto
{
	/// <summary>
	/// 原題。
	/// </summary>
	[JsonPropertyName("originalTitle")]
	public string OriginalTitle { get; set; } = string.Empty;

	/// <summary>
	/// タイトル。
	/// </summary>
	[JsonPropertyName("title")]
	public string Title { get; set; } = string.Empty;

	/// <summary>
	/// 製作国（ISO 3166-1 Alpha-2 コード）。
	/// </summary>
	[JsonPropertyName("countries")]
	public List<string> Countries { get; set; } = new();

	/// <summary>
	/// 利用言語（ISO 639-1 コード）。
	/// </summary>
	[JsonPropertyName("languages")]
	public List<string> Languages { get; set; } = new();

	/// <summary>
	/// ジャンル名一覧。
	/// </summary>
	[JsonPropertyName("genres")]
	public List<string> Genres { get; set; } = new();

	/// <summary>
	/// 公開日。
	/// </summary>
	[JsonPropertyName("releasedDate")]
	public DateOnly? ReleasedDate { get; set; }

	/// <summary>
	/// 上映時間（分）。
	/// </summary>
	[JsonPropertyName("runtime")]
	public int? Runtime { get; set; }

	/// <summary>
	/// 概要。
	/// </summary>
	[JsonPropertyName("overview")]
	public string Overview { get; set; } = string.Empty;

	/// <summary>
	/// クレジット（俳優・スタッフ）。
	/// </summary>
	[JsonPropertyName("credits")]
	public MovieImportCreditsDto Credits { get; set; } = new();

	/// <summary>
	/// シリーズ名一覧。
	/// </summary>
	[JsonPropertyName("series")]
	public List<string> Series { get; set; } = new();

	/// <summary>
	/// タグ名一覧。
	/// </summary>
	[JsonPropertyName("tags")]
	public List<string> Tags { get; set; } = new();

	/// <summary>
	/// 画像。
	/// </summary>
	[JsonPropertyName("images")]
	public List<RegisterImageDto> Images { get; set; } = new();

	/// <summary>
	/// 外部 ID。
	/// </summary>
	[JsonPropertyName("externalIds")]
	public List<ExternalServiceIdRegisterDto> ExternalIds { get; set; } = new();

	/// <summary>
	/// 制作会社名一覧。
	/// </summary>
	[JsonPropertyName("productionCompanies")]
	public List<string> ProductionCompanies { get; set; } = new();
}

/// <summary>
/// JSON インポート用クレジット DTO。
/// </summary>
public sealed class MovieImportCreditsDto
{
	/// <summary>
	/// 俳優クレジット一覧。
	/// </summary>
	[JsonPropertyName("cast")]
	public List<MovieImportCastCreditDto> Cast { get; set; } = new();

	/// <summary>
	/// スタッフクレジット一覧。
	/// </summary>
	[JsonPropertyName("crew")]
	public List<MovieImportCrewCreditDto> Crew { get; set; } = new();
}

/// <summary>
/// JSON インポート用俳優クレジット DTO。
/// </summary>
public sealed class MovieImportCastCreditDto
{
	/// <summary>
	/// 人物情報。
	/// </summary>
	[JsonPropertyName("person")]
	public PersonImportDto Person { get; set; } = new();

	/// <summary>
	/// 役名。
	/// </summary>
	[JsonPropertyName("characterName")]
	public string CharacterName { get; set; } = string.Empty;
}

/// <summary>
/// JSON インポート用スタッフクレジット DTO。
/// </summary>
public sealed class MovieImportCrewCreditDto
{
	/// <summary>
	/// 人物情報。
	/// </summary>
	[JsonPropertyName("person")]
	public PersonImportDto Person { get; set; } = new();

	/// <summary>
	/// 担当職種。
	/// </summary>
	[JsonPropertyName("job")]
	public CreditRole Job { get; set; }
}

/// <summary>
/// JSON インポート用人物 DTO。
/// </summary>
public sealed class PersonImportDto
{
	/// <summary>
	/// 名前（翻訳名）。
	/// </summary>
	[JsonPropertyName("name")]
	public string Name { get; set; } = string.Empty;

	/// <summary>
	/// 英語名。
	/// </summary>
	[JsonPropertyName("englishName")]
	public string? EnglishName { get; set; }

	/// <summary>
	/// 性別。
	/// </summary>
	[JsonPropertyName("gender")]
	public Gender? Gender { get; set; }

	/// <summary>
	/// 誕生日。
	/// </summary>
	[JsonPropertyName("birthday")]
	public DateOnly? Birthday { get; set; }

	/// <summary>
	/// 死亡日。
	/// </summary>
	[JsonPropertyName("deathDate")]
	public DateOnly? DeathDate { get; set; }

	/// <summary>
	/// 説明。
	/// </summary>
	[JsonPropertyName("biography")]
	public string? Biography { get; set; }

	/// <summary>
	/// 画像。
	/// </summary>
	[JsonPropertyName("imageUrls")]
	public List<RegisterImageDto> ImageUrls { get; set; } = new();

	/// <summary>
	/// 外部 ID。
	/// </summary>
	[JsonPropertyName("externalIds")]
	public List<ExternalServiceIdRegisterDto> ExternalIds { get; set; } = new();
}
