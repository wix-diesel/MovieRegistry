namespace UserManager.API.Domain.Entities;

/// <summary>導入前に登録済みのユーザーに対する初版免除。</summary>
public sealed class InitialDocumentExemption
{
    /// <summary>内部ユーザー ID。</summary>
    public Guid UserId { get; set; }

    /// <summary>文書種別。</summary>
    public required string Kind { get; set; }

    /// <summary>対象の版番号。</summary>
    public int Version { get; set; } = 1;
}
