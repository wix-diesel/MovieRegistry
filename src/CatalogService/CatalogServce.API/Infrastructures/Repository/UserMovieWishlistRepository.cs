using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    /// <summary>
    /// ユーザーのほしい映画（Wishlist）に関するデータアクセスを提供するリポジトリ。
    /// </summary>
    public class UserMovieWishlistRepository : IUserMovieWishlistRepository
    {
        private readonly MovieDbContext _context;

        public UserMovieWishlistRepository(MovieDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// 指定ユーザーの指定映画の Wishlist 登録を取得します。存在しない場合は null を返します。
        /// </summary>
        public async Task<UserMovieWishlist?> GetAsync(Guid userId, long movieId)
        {
            return await _context.UserMovieWishlists
                .SingleOrDefaultAsync(w => w.UserId == userId && w.MovieId == movieId)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// Wishlist 登録を追加します（Upsert・冪等）。
        /// 既に登録済みの場合は CreatedAt を変更せず既存レコードを返します。
        /// </summary>
        public async Task<UserMovieWishlist> UpsertAsync(Guid userId, long movieId)
        {
            var existing = await _context.UserMovieWishlists
                .SingleOrDefaultAsync(w => w.UserId == userId && w.MovieId == movieId)
                .ConfigureAwait(false);

            if (existing != null)
            {
                return existing;
            }

            var wishlist = new UserMovieWishlist
            {
                UserId = userId,
                MovieId = movieId,
            };

            _context.UserMovieWishlists.Add(wishlist);
            await _context.SaveChangesAsync().ConfigureAwait(false);
            return wishlist;
        }

        /// <summary>
        /// Wishlist 登録を削除します。存在しない場合は何もしません（冪等）。
        /// </summary>
        public async Task DeleteAsync(Guid userId, long movieId)
        {
            var existing = await _context.UserMovieWishlists
                .SingleOrDefaultAsync(w => w.UserId == userId && w.MovieId == movieId)
                .ConfigureAwait(false);

            if (existing != null)
            {
                _context.UserMovieWishlists.Remove(existing);
                await _context.SaveChangesAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 指定 ID の映画がカタログに存在するかを確認します。
        /// </summary>
        public async Task<bool> MovieExistsAsync(long movieId)
        {
            return await _context.Movies
                .AsNoTracking()
                .AnyAsync(m => m.Id == movieId)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// 指定ユーザーの Wishlist 登録の総数を取得します。
        /// </summary>
        public async Task<int> CountByUserAsync(Guid userId)
        {
            return await _context.UserMovieWishlists
                .AsNoTracking()
                .CountAsync(w => w.UserId == userId)
                .ConfigureAwait(false);
        }
    }
}
