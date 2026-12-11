namespace UserManager.API.Application.DTOs;

/// <summary>
/// ユーザー更新リクエスト DTO。
/// </summary>
public class UserUpdateDto
{
    /// <summary>
    /// ニックネーム（1文字以上100文字以下、必須）
    /// </summary>
    public string UserName { get; set; } = null!;

    /// <summary>
    /// 連絡先メールアドレス（RFC 5321 準拠）
    /// </summary>
    public string Email { get; set; } = null!;
}
