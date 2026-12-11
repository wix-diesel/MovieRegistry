namespace MovieRegistry.Import.API.Application.DTOs;

/// <summary>
/// 平文テキストインポートのリクエスト DTO。
/// テキストはカンマまたは改行で区切られた ID の一覧。
/// </summary>
public sealed class PlainTextImportRequest
{
    /// <summary>カンマまたは改行で区切られた ID の一覧を含む平文テキスト。</summary>
    public string Text { get; set; } = string.Empty;
}
