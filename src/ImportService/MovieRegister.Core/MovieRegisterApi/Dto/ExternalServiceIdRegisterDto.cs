using System.Text.Json.Serialization;

namespace MovieRegister.MovieRegisterApi.Dto;

/// <summary>
/// 外部 ID 登録 DTO。
/// </summary>
public sealed class ExternalServiceIdRegisterDto
{
	/// <summary>
	/// 提供元。
	/// </summary>
	[JsonPropertyName("provider")]
	public ExternalProvider Provider { get; set; }

	/// <summary>
	/// 外部 ID。
	/// </summary>
	[JsonPropertyName("externalId")]
	public string ExternalId { get; set; } = string.Empty;

	/// <summary>
	/// 参照 URL。
	/// </summary>
	[JsonPropertyName("url")]
	public string? Url { get; set; }
}
