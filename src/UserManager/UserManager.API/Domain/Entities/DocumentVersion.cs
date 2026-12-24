namespace UserManager.API.Domain.Entities;

/// <summary>利用規約またはプライバシーポリシーの一つの版。</summary>
public sealed class DocumentVersion
{
    /// <summary>文書種別（Terms または Privacy）。</summary>
    public required string Kind { get; set; }

    /// <summary>文書ごとに 1 から始まる版番号。</summary>
    public int Version { get; set; }

    /// <summary>Markdown 配信への切替前に登録した版の本文。</summary>
    public string? Body { get; set; }

    /// <summary>版別 Markdown の登録時の SHA-256。従来の DB 保存版では null。</summary>
    public string? MarkdownSha256 { get; set; }

    /// <summary>変更点。</summary>
    public required string Changes { get; set; }

    /// <summary>公開日時（UTC）。</summary>
    public DateTime PublishedAt { get; set; }

    /// <summary>施行日時（UTC）。</summary>
    public DateTime EffectiveAt { get; set; }

    /// <summary>取消日時（UTC）。未取消の場合は null。</summary>
    public DateTime? CancelledAt { get; set; }

    /// <summary>同意または確認を必須とするか。</summary>
    public required bool RequiresAction { get; set; }
}
