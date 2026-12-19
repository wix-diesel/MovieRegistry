using System.Text.Json.Serialization;

namespace UserManager.API.Application.DTOs;

/// <summary>管理者が発行する招待の入力。</summary>
/// <param name="Email">招待先の連絡先メール。</param>
/// <param name="InitialRole">承認後に付与するロール。</param>
/// <param name="TargetUserId">本人確認済みの既存 Entra ユーザーの内部 ID。</param>
/// <param name="ExpiresIn">発行から有効期限までの時間数。省略時はサーバーの既定値を使用する。</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AdminInvitationCreateDto(string? Email, string? InitialRole, Guid? TargetUserId, int? ExpiresIn);

/// <summary>管理者が招待を取り消す際の入力。</summary>
/// <param name="Reason">任意の取消理由。</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AdminInvitationRevokeDto(string? Reason);

/// <summary>招待の発行結果。</summary>
public sealed class AdminInvitationIssuedDto
{
    /// <summary>発行した招待 ID。</summary>
    public required Guid InvitationId { get; init; }

    /// <summary>有効期限（UTC）。</summary>
    public required DateTime ExpiresAt { get; init; }

    /// <summary>最初の確定応答だけに含める招待 URL。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Url { get; init; }
}

/// <summary>招待のページング結果。</summary>
/// <param name="Items">招待の概要。</param>
/// <param name="Page">ページ番号（1 始まり）。</param>
/// <param name="PageSize">ページあたりの件数。</param>
/// <param name="TotalItems">条件に合う全件数。</param>
public sealed record AdminInvitationListDto(
    IReadOnlyList<AdminInvitationListItemDto> Items, int Page, int PageSize, int TotalItems);

/// <summary>招待一覧の項目。</summary>
/// <param name="InvitationId">招待 ID。</param>
/// <param name="Email">マスク済みの招待先メール。</param>
/// <param name="InitialRole">承認後に付与するロール。</param>
/// <param name="TargetUserId">固定された既存ユーザーの内部 ID。</param>
/// <param name="Status">現在の招待状態。</param>
/// <param name="CreatedAt">発行日時（UTC）。</param>
/// <param name="ExpiresAt">有効期限（UTC）。</param>
/// <param name="ETag">取消・再発行の If-Match に指定する版。</param>
public sealed record AdminInvitationListItemDto(Guid InvitationId, string Email, string InitialRole, Guid? TargetUserId,
    string Status, DateTime CreatedAt, DateTime ExpiresAt, string ETag)
{
    /// <summary>承認待ちの申請に固定された Firebase UID。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CandidateUid { get; init; }

    /// <summary>承認待ちの申請について、プロバイダーのメールと招待先が一致するかを示す。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CandidateEmailMatches { get; init; }

    /// <summary>承認待ちの申請に記録したサインインプロバイダー。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CandidateProvider { get; init; }

    /// <summary>本人確認チャレンジの期限（UTC）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? VerificationExpiresAt { get; init; }

    /// <summary>確認済みメールを承認根拠として使える期限（UTC）。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? MailboxVerifiedUntil { get; init; }
}

/// <summary>現在の申請 UID に対する管理者の承認入力。</summary>
/// <param name="CandidateUid">一覧で照合した申請者の Firebase UID。</param>
/// <param name="Code">既知の連絡経路で申請者から確認したチャレンジ。</param>
/// <param name="VerificationMethod">本人確認または手動メール確認。</param>
/// <param name="VerificationBasis">確認に使用した既知の経路、または招待先メール。</param>
/// <param name="ConfirmEmailMismatch">招待先とプロバイダーのメールが異なる場合の明示承認。</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AdminInvitationApproveDto(string? CandidateUid, string? Code, string? VerificationMethod,
    string? VerificationBasis, bool ConfirmEmailMismatch = false);

/// <summary>招待承認後の内部 ID と有効化の進行状態。</summary>
/// <param name="UserId">確定済みの内部ユーザー ID。</param>
/// <param name="Status">ユーザーの現在の登録状態。</param>
/// <param name="Sync">現在の Claims 同期状態。</param>
public sealed record AdminInvitationApprovalDto(Guid UserId, string Status, AdminClaimsSyncStateDto Sync);

/// <summary>本人による新規アカウント招待の入力。</summary>
/// <param name="Email">招待先のメールアドレス。</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UserInvitationCreateDto(string? Email);

/// <summary>本人向け招待の発行権限。</summary>
/// <param name="CanInvite">招待発行を許可するか。</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UserInvitationPermissionDto([property: JsonRequired] bool CanInvite);
