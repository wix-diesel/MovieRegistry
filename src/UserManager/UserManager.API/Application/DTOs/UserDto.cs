using System.Text.Json.Serialization;

namespace UserManager.API.Application.DTOs;

/// <summary>
/// ユーザー情報のレスポンス DTO。
/// </summary>
public class UserDto
{
    /// <summary>
    /// システム内部識別子（DB 採番の GUID）
    /// </summary>
    public Guid UserId { get; set; }

    /// <summary>
    /// 連絡先メールアドレス
    /// </summary>
    public string Email { get; set; } = null!;

    /// <summary>
    /// ニックネーム
    /// </summary>
    public string UserName { get; set; } = null!;

    /// <summary>
    /// サムネイル画像の公開 URL。未設定の場合は null。
    /// </summary>
    public string? ThumbnailUrl { get; set; }

    /// <summary>Firebase モードで DB に保存されているロール。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Role { get; set; }

    /// <summary>Firebase モードで DB に保存されているユーザー状態。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Status { get; set; }

    /// <summary>Firebase モードの Claims 同期状態とバージョン。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AdminClaimsSyncStateDto? ClaimsSync { get; set; }

    internal string? ThumbnailBlobName { get; set; }

    internal string? ETag { get; set; }
}
