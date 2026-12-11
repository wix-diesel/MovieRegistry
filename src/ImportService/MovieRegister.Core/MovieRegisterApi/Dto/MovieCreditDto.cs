using System.Text.Json.Serialization;

namespace MovieRegister.MovieRegisterApi.Dto;

/// <summary>
/// 映画クレジット DTO（レガシー - 互換性のために残す）。
/// </summary>
[Obsolete("Use MovieCastCreditDto and MovieCrewCreditDto instead")]
public sealed class MovieCreditDto
{
	/// <summary>
	/// 人物 ID。
	/// </summary>
	[JsonPropertyName("personId")]
	public long PersonId { get; set; }

	/// <summary>
	/// 役割。
	/// </summary>
	[JsonPropertyName("role")]
	public CreditRole Role { get; set; }

	/// <summary>
	/// 役名。
	/// </summary>
	[JsonPropertyName("characterName")]
	public string? CharacterName { get; set; }
}

/// <summary>
/// 俳優クレジット DTO。
/// </summary>
public sealed class MovieCastCreditDto
{
	/// <summary>
	/// 人物 ID。
	/// </summary>
	[JsonPropertyName("personId")]
	public long PersonId { get; set; }

	/// <summary>
	/// 役名。
	/// </summary>
	[JsonPropertyName("characterName")]
	public string CharacterName { get; set; } = string.Empty;
}

/// <summary>
/// スタッフクレジット DTO。
/// </summary>
public sealed class MovieCrewCreditDto
{
	/// <summary>
	/// 人物 ID。
	/// </summary>
	[JsonPropertyName("personId")]
	public long PersonId { get; set; }

	/// <summary>
	/// 担当職種。
	/// </summary>
	[JsonPropertyName("job")]
	public CreditRole Job { get; set; }
}

/// <summary>
/// 映画クレジット入力用 DTO（俳優・スタッフを分けた形式）。
/// </summary>
public sealed class MovieCreditsDto
{
	/// <summary>
	/// 俳優クレジット一覧。
	/// </summary>
	[JsonPropertyName("cast")]
	public List<MovieCastCreditDto> Cast { get; set; } = new();

	/// <summary>
	/// スタッフクレジット一覧。
	/// </summary>
	[JsonPropertyName("crew")]
	public List<MovieCrewCreditDto> Crew { get; set; } = new();
}
