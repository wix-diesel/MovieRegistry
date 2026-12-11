using System.Text.Json.Serialization;

namespace MovieRegister.MovieRegisterApi.Dto;

/// <summary>
/// 映画更新リクエスト DTO。
/// 画像データは更新しないため、既存の画像を保持する形で送信する。
/// </summary>
public sealed class MovieUpdateRequestDto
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
	public List<CountryCode> Countries { get; set; } = new();

	/// <summary>
	/// 利用言語（ISO 639-1 コード）。
	/// </summary>
	[JsonPropertyName("languages")]
	public List<LanguageCode> Languages { get; set; } = new();

	/// <summary>
	/// ジャンル ID。
	/// </summary>
	[JsonPropertyName("genreIds")]
	public List<int> GenreIds { get; set; } = new();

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
	public MovieCreditsDto Credits { get; set; } = new();

	/// <summary>
	/// シリーズ ID。
	/// </summary>
	[JsonPropertyName("seriesIds")]
	public List<int> SeriesIds { get; set; } = new();

	/// <summary>
	/// タグ ID。
	/// </summary>
	[JsonPropertyName("tagIds")]
	public List<long> TagIds { get; set; } = new();

	/// <summary>
	/// 画像。画像データの更新は行わないため、既存の画像を保持する形で送信する。
	/// </summary>
	[JsonPropertyName("images")]
	public List<RegisterImageDto> Images { get; set; } = new();

	/// <summary>
	/// 外部 ID。
	/// </summary>
	[JsonPropertyName("externalIds")]
	public List<ExternalServiceIdRegisterDto> ExternalIds { get; set; } = new();

	/// <summary>
	/// 制作会社 ID。
	/// </summary>
	[JsonPropertyName("productionCompanyIds")]
	public List<int> ProductionCompanyIds { get; set; } = new();
}
