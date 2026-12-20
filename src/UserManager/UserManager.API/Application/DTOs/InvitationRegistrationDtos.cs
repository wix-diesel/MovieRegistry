using System.Text.Json.Serialization;

namespace UserManager.API.Application.DTOs;

/// <summary>初回設定を確認する招待トークン。</summary>
public sealed record InvitationPreviewRequestDto(string? Token);

/// <summary>新規登録または移行の区分と、現行版に対して必要な文書操作。</summary>
public sealed record InvitationPreviewDto(string Kind, IReadOnlyList<RequiredDocumentActionDto> RequiredActions);

/// <summary>招待を使ったユーザー登録。</summary>
public sealed class InvitationAcceptDto
{
    /// <summary>発行時に渡された招待トークン。</summary>
    public string? Token { get; init; }
    /// <summary>新規登録に必須のユーザー名。移行招待では指定しない。</summary>
    public string? UserName { get; init; }
    /// <summary>本人に必要な文書操作。必要な操作がなければ空配列を指定する。</summary>
    public IReadOnlyList<DocumentActionSubmissionDto?>? Actions { get; init; }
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
