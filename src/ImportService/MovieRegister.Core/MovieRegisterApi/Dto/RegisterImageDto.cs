using System.Text.Json.Serialization;

namespace MovieRegister.MovieRegisterApi.Dto;

/// <summary>
/// 画像登録 DTO。
/// </summary>
public sealed class RegisterImageDto
{
	/// <summary>
	/// 画像パス。
	/// </summary>
	[JsonPropertyName("path")]
	public string Path { get; set; } = string.Empty;

	/// <summary>
	/// 説明。
	/// </summary>
	[JsonPropertyName("description")]
	public string? Description { get; set; }
}
