namespace UserManager.API.Domain.Entities;

/// <summary>利用規約への同意またはプライバシーポリシーの確認。</summary>
public sealed class DocumentAction
{
    /// <summary>内部ユーザー ID。</summary>
    public Guid UserId { get; set; }

    /// <summary>文書種別。</summary>
    public required string Kind { get; set; }

    /// <summary>対象の版番号。</summary>
    public int Version { get; set; }

    /// <summary>操作種別（Agree または Acknowledge）。</summary>
    public required string Action { get; set; }

    /// <summary>操作日時（UTC）。</summary>
    public DateTime ActedAt { get; set; }

    /// <summary>操作元。</summary>
    public required string Source { get; set; }
}
