using System.Text.Json.Serialization;

namespace UserManager.API.Application.DTOs;

/// <summary>招待を使ったユーザー登録。</summary>
public sealed class InvitationAcceptDto
{
    /// <summary>発行時に渡された招待トークン。</summary>
    public string? Token { get; init; }
    /// <summary>任意の表示名。省略時は認証情報などから設定する。</summary>
    public string? UserName { get; init; }
}

/// <summary>手動送付されたコードによるメール確認。</summary>
public sealed class InvitationVerifyDto
{
    /// <summary>招待先に手動送付されたコード。</summary>
    public string? Code { get; init; }
}

/// <summary>認証された本人の申請状態。</summary>
public sealed class InvitationRegistrationDto
{
    /// <summary>本人の招待 ID。申請がなければ null。</summary>
    public Guid? InvitationId { get; init; }
    /// <summary>登録または招待申請の状態。</summary>
    public required string Status { get; init; }
    /// <summary>本人確認チャレンジの期限（UTC）。</summary>
    public DateTime? VerificationExpiresAt { get; init; }
    /// <summary>手動メール確認が完了したか。</summary>
    public bool MailboxVerified { get; init; }
    /// <summary>新規発行時だけ本人へ返す確認チャレンジ。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Challenge { get; init; }
}

/// <summary>管理者が招待先へ手動で届けるメール確認チャレンジ。</summary>
public sealed class InvitationMailboxChallengeDto
{
    /// <summary>対象の招待 ID。</summary>
    public Guid InvitationId { get; init; }
    /// <summary>コードの送付先。</summary>
    public string Email { get; init; } = null!;
    /// <summary>手動メール確認期限（UTC）。</summary>
    public DateTime? ExpiresAt { get; init; }
    /// <summary>新規発行時だけ返す手動メール確認コード。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Code { get; init; }
}
