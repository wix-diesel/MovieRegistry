using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    /// <summary>
    /// ユーザーの映画レビュー（評価）に関するデータアクセスを提供するリポジトリ。
    /// </summary>
    public class UserMovieReviewRepository : IUserMovieReviewRepository
    {
        private readonly MovieDbContext _context;

        public UserMovieReviewRepository(MovieDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// 指定ユーザーの指定映画のレビューを取得します。存在しない場合は null を返します。
        /// </summary>
        public async Task<UserMovieReview?> GetAsync(Guid userId, long movieId)
        {
            return await _context.UserMovieReviews
                .SingleOrDefaultAsync(r => r.UserId == userId && r.MovieId == movieId)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// 指定ユーザーの複数映画のレビューを一括取得します。映画IDをキー、評価点数を値とする辞書を返します。
        /// </summary>
        public async Task<Dictionary<long, int>> GetByMovieIdsAsync(Guid userId, IEnumerable<long> movieIds)
        {
            var movieIdList = movieIds.ToList();
            return await _context.UserMovieReviews
                .Where(r => r.UserId == userId && movieIdList.Contains(r.MovieId))
                .ToDictionaryAsync(r => r.MovieId, r => r.Rating)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// レビューを追加または更新します（Upsert）。
        /// </summary>
        public async Task<UserMovieReview> UpsertAsync(UserMovieReview review)
        {
            var existing = await _context.UserMovieReviews
                .SingleOrDefaultAsync(r => r.UserId == review.UserId && r.MovieId == review.MovieId)
                .ConfigureAwait(false);

            if (existing == null)
            {
                _context.UserMovieReviews.Add(review);
            }
            else
            {
                existing.Rating = review.Rating;
                existing.UpdatedAt = DateTime.UtcNow;
            }

            await _context.SaveChangesAsync().ConfigureAwait(false);
            return existing ?? review;
        }

        /// <summary>
        /// レビューを削除します。存在しない場合は何もしません。
        /// </summary>
        public async Task DeleteAsync(Guid userId, long movieId)
        {
            var existing = await _context.UserMovieReviews
                .SingleOrDefaultAsync(r => r.UserId == userId && r.MovieId == movieId)
                .ConfigureAwait(false);

            if (existing != null)
            {
                _context.UserMovieReviews.Remove(existing);
                await _context.SaveChangesAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 指定ユーザーが投稿したレビューの総数を取得します。
        /// </summary>
        public async Task<int> CountByUserAsync(Guid userId)
        {
            return await _context.UserMovieReviews
                .AsNoTracking()
                .CountAsync(r => r.UserId == userId)
                .ConfigureAwait(false);
        }
    }
}
