namespace UserManager.API.Domain.Entities;

/// <summary>Firebase の UID と不変の内部ユーザー ID の明示的な対応。</summary>
public class UserIdentity
{
    /// <summary>紐付けの識別子。</summary>
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>既存の内部ユーザー ID。</summary>
    public Guid UserId { get; set; }

    /// <summary>認証基盤。OAuth のプロバイダー名ではなく Firebase を保持する。</summary>
    public string IdentityProvider { get; set; } = "Firebase";

    /// <summary>Firebase プロジェクトの発行者 URL。</summary>
    public string Issuer { get; set; } = null!;

    /// <summary>大文字小文字を区別する Firebase UID。</summary>
    public string ExternalUserId { get; set; } = null!;

    /// <summary>紐付け日時（UTC）。</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>失効日時（UTC）。null の行だけが有効。</summary>
    public DateTime? RevokedAt { get; set; }
}
