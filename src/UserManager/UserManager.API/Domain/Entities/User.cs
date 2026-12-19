namespace UserManager.API.Domain.Entities;

/// <summary>
/// ユーザーエンティティ。独自に採番する内部 GUID をプライマリキーとして使用し、
/// Entra ID の OID は <see cref="EntraObjectId"/> として別に保持する。
/// </summary>
public class User
{
    /// <summary>
    /// システム内部識別子（DB 採番の GUID、不変）
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// 旧 Entra OID。既存ログインの照合と移行履歴に保持し、内部 ID と混同しない。
    /// </summary>
    public Guid? EntraObjectId { get; set; }

    /// <summary>
    /// 連絡先メールアドレス（変更可）
    /// </summary>
    public string Email { get; set; } = null!;

    /// <summary>固定照合順序で空白除去・大文字化した検索用メール。DB が計算する。</summary>
    public string NormalizedEmail { get; private set; } = string.Empty;

    /// <summary>セッションの認証時刻の下限（UTC）。null は失効基準なし。</summary>
    public DateTime? SessionValidAfter { get; set; }

    /// <summary>SQL Server が生成する更新競合検出用の値。</summary>
    public byte[] RowVersion { get; set; } = [];

    /// <summary>
    /// ユーザーが登録したニックネーム（変更可）
    /// </summary>
    public string UserName { get; set; } = null!;

    /// <summary>
    /// サムネイル画像 URL（本フィーチャーでは常に null）
    /// </summary>
    public string? ThumbnailUrl { get; set; }

    /// <summary>
    /// アプリロール（User / Writer / Admin のいずれか）
    /// </summary>
    public string Role { get; set; } = AppRoles.User;

    /// <summary>管理者が一般ユーザー向けの招待発行を許可したかどうか。</summary>
    public bool CanInvite { get; set; }

    /// <summary>
    /// 利用状態。同期処理の状態とは別に管理する。
    /// </summary>
    public string Status { get; set; } = UserStatuses.Active;

    /// <summary>
    /// 最終ログイン日時（UTC）。null は未ログイン。
    /// </summary>
    public DateTime? LastLoginAt { get; set; }

    /// <summary>
    /// 登録日時（UTC）
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// 更新日時（UTC）
    /// </summary>
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
