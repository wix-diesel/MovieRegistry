using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// ユーザーのほしい映画（Wishlist）リポジトリのインターフェース。
    /// </summary>
    public interface IUserMovieWishlistRepository
    {
        /// <summary>
        /// 指定ユーザーの指定映画の Wishlist 登録を取得します。存在しない場合は null を返します。
        /// </summary>
        Task<UserMovieWishlist?> GetAsync(Guid userId, long movieId);

        /// <summary>
        /// Wishlist 登録を追加します（Upsert・冪等）。
        /// 既に登録済みの場合は CreatedAt を変更せず既存レコードを返します。
        /// </summary>
        Task<UserMovieWishlist> UpsertAsync(Guid userId, long movieId);

        /// <summary>
        /// Wishlist 登録を削除します。存在しない場合は何もしません（冪等）。
        /// </summary>
        Task DeleteAsync(Guid userId, long movieId);

        /// <summary>
        /// 指定 ID の映画がカタログに存在するかを確認します。
        /// </summary>
        Task<bool> MovieExistsAsync(long movieId);

        /// <summary>
        /// 指定ユーザーの Wishlist 登録の総数を取得します。
        /// </summary>
        Task<int> CountByUserAsync(Guid userId);
    }
}
