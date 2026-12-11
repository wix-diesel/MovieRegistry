namespace UserManager.API.Application.DTOs;

/// <summary>
/// 管理者向けユーザーサマリ（総数 / アクティブ / 登録待ち）。
/// </summary>
public class AdminUserSummaryDto
{
    /// <summary>総ユーザー数。</summary>
    public int TotalCount { get; set; }

    /// <summary>アクティブ数（直近1か月以内ログイン、境界 inclusive）。</summary>
    public int ActiveCount { get; set; }

    /// <summary>登録待ち（Pending）数。</summary>
    public int PendingCount { get; set; }
}
