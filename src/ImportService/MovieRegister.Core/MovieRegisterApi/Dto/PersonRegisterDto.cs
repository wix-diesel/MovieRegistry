using System.Text.Json.Serialization;

namespace MovieRegister.MovieRegisterApi.Dto;

/// <summary>
/// 人物登録 DTO。
/// </summary>
public sealed class PersonRegisterDto
{
	/// <summary>
	/// 名前（翻訳名）。
	/// </summary>
	[JsonPropertyName("name")]
	public string Name { get; set; } = string.Empty;

	/// <summary>
	/// 性別。
	/// </summary>
	[JsonPropertyName("gender")]
	public Gender? Gender { get; set; }

	/// <summary>
	/// 英語名。
	/// </summary>
	[JsonPropertyName("englishName")]
	public string? EnglishName { get; set; }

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
