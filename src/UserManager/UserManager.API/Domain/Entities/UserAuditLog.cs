namespace UserManager.API.Domain.Entities;

/// <summary>
/// ユーザーステータスの定数。
/// </summary>
public static class UserStatuses
{
    /// <summary>アクティブ（ロール割り当て済み）。</summary>
    public const string Active = "Active";

    /// <summary>登録待ち（ロール未割り当て）。</summary>
    public const string Pending = "Pending";

    /// <summary>招待済み。</summary>
    public const string Invited = "Invited";

    /// <summary>本人確認・管理者承認待ち。</summary>
    public const string PendingApproval = "PendingApproval";

    /// <summary>承認後または再開時の有効化待ち。</summary>
    public const string PendingActivation = "PendingActivation";

    /// <summary>利用停止。</summary>
    public const string Suspended = "Suspended";

    /// <summary>論理削除済み。</summary>
    public const string Deleted = "Deleted";
}

/// <summary>監査の GUID が表す識別子の種類。</summary>
public static class UserAuditIdKinds
{
    /// <summary>旧 Entra OID。過去行と既存経路の既定値。</summary>
    public const string LegacyEntraOid = "LegacyEntraOid";

    /// <summary>不変の内部ユーザー ID。</summary>
    public const string InternalUserId = "InternalUserId";

    /// <summary>保守運用台帳で識別する実行者。</summary>
    public const string MaintenanceOperator = "MaintenanceOperator";

    /// <summary>登録前の Firebase 申請者。</summary>
    public const string FirebaseUid = "FirebaseUid";

    /// <summary>申請対象の招待 ID。</summary>
    public const string InvitationId = "InvitationId";
}

/// <summary>
/// 監査ログの操作種別の定数。
/// </summary>
public static class UserAuditActions
{
    /// <summary>本人によるプロフィール更新。</summary>
    public const string ProfileUpdate = "ProfileUpdate";

    /// <summary>本人によるサムネイル保存。</summary>
    public const string ThumbnailUpdate = "ThumbnailUpdate";

    /// <summary>ユーザー登録。</summary>
    public const string Create = "Create";

    /// <summary>ロール変更。</summary>
    public const string RoleChange = "RoleChange";

    /// <summary>管理者によるユーザー一覧の閲覧。</summary>
    public const string List = "List";

    /// <summary>Claims 同期状態の閲覧。</summary>
    public const string ClaimsSyncRead = "ClaimsSyncRead";

    /// <summary>Claims 手動同期の受付。</summary>
    public const string ClaimsResync = "ClaimsResync";

    /// <summary>利用停止または再開の受付。</summary>
    public const string StatusChange = "StatusChange";

    /// <summary>ユーザー削除。</summary>
    public const string Delete = "Delete";

    /// <summary>一般ユーザーの招待権限の変更。</summary>
    public const string InvitationPermission = "InvitationPermission";

    /// <summary>一般ユーザーによる招待の発行。</summary>
    public const string UserInvitationIssue = "UserInvitationIssue";

    /// <summary>招待の発行。</summary>
    public const string InvitationIssue = "InvitationIssue";

    /// <summary>招待一覧の閲覧。</summary>
    public const string InvitationList = "InvitationList";

    /// <summary>招待の取消。</summary>
    public const string InvitationRevoke = "InvitationRevoke";

    /// <summary>招待の再発行。</summary>
    public const string InvitationReissue = "InvitationReissue";

    /// <summary>招待の受諾。</summary>
    public const string InvitationAccept = "InvitationAccept";

    /// <summary>手動メール確認コードの発行。</summary>
    public const string InvitationMailboxIssue = "InvitationMailboxIssue";

    /// <summary>手動メール確認コードの照合。</summary>
    public const string InvitationVerify = "InvitationVerify";

    /// <summary>本人確認済みの招待の管理者承認。</summary>
    public const string InvitationApprove = "InvitationApprove";
}

/// <summary>
/// 監査ログの結果区分の定数。
/// </summary>
public static class UserAuditResults
{
    /// <summary>成功。</summary>
    public const string Success = "Success";

    /// <summary>失敗（ガード拒否を含む）。</summary>
    public const string Failure = "Failure";
}

/// <summary>
/// ユーザー登録・ロール変更・削除の監査ログ。追記専用で更新・削除は行わない。
/// </summary>
public class UserAuditLog
{
    /// <summary>
    /// ログ識別子（DB 生成）
    /// </summary>
    public Guid Id { get; set; }

    /// <summary>
    /// 操作種別
    /// </summary>
    public string Action { get; set; } = null!;

    /// <summary>
    /// 実行者の識別子。意味は ActorIdKind で判別する。
    /// </summary>
    public Guid ActorUserId { get; set; }

    /// <summary>
    /// 実行者のメールアドレス（クレームから記録）
    /// </summary>
    public string? ActorEmail { get; set; }

    /// <summary>
    /// 対象の識別子。意味は TargetIdKind で判別する。Guid.Empty は対象未確定。
    /// </summary>
    public Guid TargetUserId { get; set; }

    /// <summary>
    /// 対象ユーザーのメールアドレス（削除後の追跡用に値で保持）
    /// </summary>
    public string? TargetEmail { get; set; }

    /// <summary>
    /// 結果区分（Success / Failure）
    /// </summary>
    public string Result { get; set; } = null!;

    /// <summary>
    /// 補足（ロール変更内容や失敗理由など）
    /// </summary>
    public string? Detail { get; set; }

    /// <summary>実行者 ID の種類。既存経路では旧 OID のまま記録する。</summary>
    public string ActorIdKind { get; set; } = UserAuditIdKinds.LegacyEntraOid;

    /// <summary>対象 ID の種類。過去行を内部 GUID として解釈しない。</summary>
    public string TargetIdKind { get; set; } = UserAuditIdKinds.LegacyEntraOid;

    /// <summary>実行者の Firebase UID。旧経路では null。</summary>
    public string? ActorFirebaseUid { get; set; }

    /// <summary>登録前の申請者を識別する Firebase 発行者。</summary>
    public string? ActorFirebaseIssuer { get; set; }

    /// <summary>操作を識別する冪等キー。生のトークンは保存しない。</summary>
    public string? OperationId { get; set; }

    /// <summary>業務操作の受付・成功確定を表す行。同期試行や過去監査は false。</summary>
    public bool IsOperationReceipt { get; set; }

    /// <summary>受付入力の SHA-256 ハッシュ。同じ操作 ID での入力差異を検出する。</summary>
    public byte[]? RequestHash { get; set; }

    /// <summary>関連する処理の追跡 ID。</summary>
    public string? CorrelationId { get; set; }

    /// <summary>操作で意図した Claims のバージョン。</summary>
    public long? DesiredVersion { get; set; }

    /// <summary>承認時の本人確認方法。</summary>
    public string? VerificationMethod { get; set; }

    /// <summary>変更前の状態。秘密情報を含めない。</summary>
    public string? BeforeState { get; set; }

    /// <summary>変更後の状態。秘密情報を含めない。</summary>
    public string? AfterState { get; set; }

    /// <summary>
    /// 記録日時（UTC）
    /// </summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
