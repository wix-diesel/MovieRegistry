using System.Text.Json.Serialization;

namespace MovieRegister.MovieRegisterApi.Dto;

/// <summary>
/// 国 DTO。
/// </summary>
public sealed class CountryDto
{
	/// <summary>
	/// ID。
	/// </summary>
	[JsonPropertyName("id")]
	public int Id { get; set; }

	/// <summary>
	/// ISO コード。
	/// </summary>
	[JsonPropertyName("isoCode")]
	public string IsoCode { get; set; } = string.Empty;

	/// <summary>
	/// 国名。
	/// </summary>
	[JsonPropertyName("name")]
	public string Name { get; set; } = string.Empty;
}
