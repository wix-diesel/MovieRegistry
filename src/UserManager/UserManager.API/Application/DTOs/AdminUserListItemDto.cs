using System.Text.Json.Serialization;

namespace UserManager.API.Application.DTOs;

/// <summary>
/// 管理者向けユーザー一覧の 1 行を表す DTO。
/// </summary>
public class AdminUserListItemDto
{
    /// <summary>ユーザー識別子（DB 採番の内部 GUID）。</summary>
    public Guid UserId { get; set; }

    /// <summary>メールアドレス。</summary>
    public string Email { get; set; } = null!;

    /// <summary>表示名。</summary>
    public string UserName { get; set; } = null!;

    /// <summary>アバター画像 URL（null 時はプレースホルダー表示）。</summary>
    public string? ThumbnailUrl { get; set; }

    /// <summary>アプリロール（User / Writer / Admin）。</summary>
    public string Role { get; set; } = null!;

    /// <summary>一般ユーザー向けの招待発行を許可しているか。</summary>
    public bool CanInvite { get; set; }

    /// <summary>ステータス（Active / Pending）。</summary>
    public string Status { get; set; } = null!;

    /// <summary>登録日時（UTC）。</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>最終ログイン日時（UTC）。null は未ログイン。</summary>
    public DateTime? LastLoginAt { get; set; }

    /// <summary>ロール更新時の If-Match に渡す強い ETag。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ETag { get; set; }

    /// <summary>現在の Claims 同期状態。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AdminClaimsSyncStateDto? ClaimsSync { get; set; }
}
