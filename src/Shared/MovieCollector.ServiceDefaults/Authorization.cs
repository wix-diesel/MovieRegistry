namespace Microsoft.Extensions.Hosting;

/// <summary>
/// アプリケーション全体で共有するロール名。Firebase のアプリクレームで使用する。
/// </summary>
public static class AppRoles
{
    /// <summary>一般ユーザー。参照および個人データの編集が可能。</summary>
    public const string User = "User";

    /// <summary>編集者。共有カタログの編集が可能。</summary>
    public const string Writer = "Writer";

    /// <summary>管理者。</summary>
    public const string Admin = "Admin";
}
