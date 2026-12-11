using DotNext;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// ユーザーダッシュボードの統計情報を提供するサービスのインターフェース。
    /// </summary>
    public interface IUserDashboardService
    {
        /// <summary>
        /// 指定ユーザーのダッシュボード統計情報（所有映画数・Wishlist 数・レビュー数）を取得します。
        /// </summary>
        Task<Result<UserDashboardStatsDto>> GetStatsAsync(Guid userId);
    }
}
