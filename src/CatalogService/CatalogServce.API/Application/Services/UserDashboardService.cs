using DotNext;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// ユーザーダッシュボードの統計情報を集計するサービスクラス。
    /// </summary>
    public class UserDashboardService : IUserDashboardService
    {
        private readonly ILogger<UserDashboardService> _logger;
        private readonly IUserMovieOwnershipRepository _ownershipRepository;
        private readonly IUserMovieWishlistRepository _wishlistRepository;
        private readonly IUserMovieReviewRepository _reviewRepository;

        public UserDashboardService(
            ILogger<UserDashboardService> logger,
            IUserMovieOwnershipRepository ownershipRepository,
            IUserMovieWishlistRepository wishlistRepository,
            IUserMovieReviewRepository reviewRepository)
        {
            _logger = logger;
            _ownershipRepository = ownershipRepository;
            _wishlistRepository = wishlistRepository;
            _reviewRepository = reviewRepository;
        }

        /// <summary>
        /// 指定ユーザーのダッシュボード統計情報（所有映画数・Wishlist 数・レビュー数）を取得します。
        /// </summary>
        public async Task<Result<UserDashboardStatsDto>> GetStatsAsync(Guid userId)
        {
            try
            {
                // 同一 DbContext を共有するため直列に集計する
                var ownedCount = await _ownershipRepository.CountByUserAsync(userId).ConfigureAwait(false);
                var wishlistCount = await _wishlistRepository.CountByUserAsync(userId).ConfigureAwait(false);
                var reviewCount = await _reviewRepository.CountByUserAsync(userId).ConfigureAwait(false);

                return Result.FromValue(new UserDashboardStatsDto
                {
                    OwnedMovieCount = ownedCount,
                    WishlistCount = wishlistCount,
                    ReviewCount = reviewCount,
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "ダッシュボード統計情報の取得中にエラーが発生しました。UserId={UserId}", userId);
                return Result.FromException<UserDashboardStatsDto>(ex);
            }
        }
    }
}
