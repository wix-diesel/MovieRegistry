namespace UserManager.API.Application.DTOs;

/// <summary>
/// 管理者向けユーザー一覧のレスポンス（サマリ + 一覧 + ページング）。
/// </summary>
public class AdminUserListResponseDto
{
    /// <summary>サマリ集計。</summary>
    public AdminUserSummaryDto Summary { get; set; } = new();

    /// <summary>一覧行（ページング適用）。</summary>
    public IReadOnlyList<AdminUserListItemDto> Items { get; set; } = [];

    /// <summary>現在ページ（1 始まり）。</summary>
    public int Page { get; set; }

    /// <summary>1 ページ件数。</summary>
    public int PageSize { get; set; }

    /// <summary>フィルタ後総件数（= 総ユーザー数）。</summary>
    public int TotalItems { get; set; }
}
