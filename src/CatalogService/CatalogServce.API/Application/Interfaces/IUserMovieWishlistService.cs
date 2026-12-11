using DotNext;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// ユーザーのほしい映画（Wishlist）サービスのインターフェース。
    /// </summary>
    public interface IUserMovieWishlistService
    {
        /// <summary>
        /// 指定ユーザーの指定映画の Wishlist 登録を取得します。未登録の場合は null を返します。
        /// </summary>
        Task<Result<UserMovieWishlistDto?>> GetAsync(Guid userId, long movieId);

        /// <summary>
        /// Wishlist へ登録します（Upsert・冪等）。
        /// 映画がカタログに存在しない場合は KeyNotFoundException を含む Result を返します。
        /// </summary>
        Task<Result<UserMovieWishlistDto>> UpsertAsync(Guid userId, long movieId);

        /// <summary>
        /// Wishlist 登録を解除します（冪等）。
        /// </summary>
        Task<Result<bool>> DeleteAsync(Guid userId, long movieId);
    }
}
