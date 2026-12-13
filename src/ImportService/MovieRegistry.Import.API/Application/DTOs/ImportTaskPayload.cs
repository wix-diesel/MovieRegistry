using System.Text.Json.Serialization;
using MovieCollector.Shared.Enums;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Services;

namespace MovieRegistry.Import.API.Application.DTOs;

/// <summary>
/// インポートタスクのペイロード。DB に JSON シリアライズして保存する。
/// </summary>
public sealed class ImportTaskPayload
{
    /// <summary>ペイロードの種別。"csv"、"json"、または "plaintext"。</summary>
    [JsonPropertyName("type")]
    public string Type { get; set; } = string.Empty;

    /// <summary>放送予定の入力（Type が "broadcast" の場合に使用）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BroadcastImportRequest? Broadcast { get; set; }

    /// <summary>CSV テキスト（Type が "csv" の場合に使用）。</summary>
    [JsonPropertyName("csvText")]
    public string? CsvText { get; set; }

    /// <summary>外部プロバイダー（Type が "csv" の場合に使用）。</summary>
    [JsonPropertyName("provider")]
    public ExternalProvider Provider { get; set; }

    /// <summary>一括登録する作品種別。未指定の CSV は従来どおり各行の Type 列を使用する。</summary>
    [JsonPropertyName("contentType")]
    public ExternalContentType? ContentType { get; set; }

    /// <summary>映画データの一覧（Type が "json" の場合に使用）。</summary>
    [JsonPropertyName("movies")]
    public List<MovieImportDto>? Movies { get; set; }

    /// <summary>平文テキスト（Type が "plaintext" の場合に使用）。カンマまたは改行区切りの ID 一覧。</summary>
    [JsonPropertyName("plainText")]
    public string? PlainText { get; set; }

    /// <summary>同一映画が既に登録されている場合の処理モード（既定はスキップ）。</summary>
    [JsonPropertyName("duplicateMode")]
    public DuplicateHandlingMode DuplicateMode { get; set; } = DuplicateHandlingMode.Skip;
}
