namespace UserManager.API.Domain.Entities;

/// <summary>招待と本人確認申請。秘密値は SHA-256 ハッシュだけを保持する。</summary>
public class UserInvitation
{
    /// <summary>招待識別子。</summary>
    public Guid Id { get; set; }
    /// <summary>招待先の連絡先メール。認証 ID としては使用しない。</summary>
    public string Email { get; set; } = null!;
    /// <summary>招待トークンの SHA-256 ハッシュ。</summary>
    public byte[] TokenHash { get; set; } = null!;
    /// <summary>承認後に付与するロール。</summary>
    public string InitialRole { get; set; } = AppRoles.User;
    /// <summary>既存ユーザーを招待する場合の固定した内部 ID。</summary>
    public Guid? TargetUserId { get; set; }
    /// <summary>招待期限（UTC）。</summary>
    public DateTime ExpiresAt { get; set; }
    /// <summary>受諾を確定した日時（UTC）。申請だけでは設定しない。</summary>
    public DateTime? AcceptedAt { get; set; }
    /// <summary>取消日時（UTC）。</summary>
    public DateTime? RevokedAt { get; set; }
    /// <summary>発行者の内部 ID。</summary>
    public Guid CreatedBy { get; set; }
    /// <summary>発行日時（UTC）。</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>申請した Firebase プロジェクトの発行者。</summary>
    public string? CandidateIssuer { get; set; }
    /// <summary>招待を取得した申請者の Firebase UID。</summary>
    public string? CandidateFirebaseUid { get; set; }
    /// <summary>サーバーで確認した OAuth プロバイダー。</summary>
    public string? CandidateProvider { get; set; }
    /// <summary>サーバーで確認したプロバイダー側の識別子。</summary>
    public string? CandidateProviderSubject { get; set; }
    /// <summary>申請 UID を確保した日時（UTC）。</summary>
    public DateTime? ClaimedAt { get; set; }
    /// <summary>承認後に登録する表示名。</summary>
    public string? CandidateUserName { get; set; }
    /// <summary>プロバイダーのメールと招待先の一致有無。取得できない場合は null。</summary>
    public bool? CandidateEmailMatches { get; set; }
    /// <summary>手動メール確認コードの SHA-256 ハッシュ。</summary>
    public byte[]? MailboxChallengeHash { get; set; }
    /// <summary>手動メール確認期限（UTC）。</summary>
    public DateTime? MailboxExpiresAt { get; set; }
    /// <summary>現行の手動メール確認コードの失敗回数。</summary>
    public int MailboxFailedAttempts { get; set; }
    /// <summary>本人確認方法。</summary>
    public string? VerificationMethod { get; set; }
    /// <summary>本人確認チャレンジの SHA-256 ハッシュ。</summary>
    public byte[]? VerificationChallengeHash { get; set; }
    /// <summary>本人確認の期限（UTC）。</summary>
    public DateTime? VerificationExpiresAt { get; set; }
    /// <summary>本人確認日時（UTC）。</summary>
    public DateTime? VerifiedAt { get; set; }
    /// <summary>承認者の内部 ID。</summary>
    public Guid? ApprovedBy { get; set; }
    /// <summary>管理者承認日時（UTC）。</summary>
    public DateTime? ApprovedAt { get; set; }
    /// <summary>競合検出用の SQL Server rowversion。</summary>
    public byte[] RowVersion { get; set; } = [];
}
