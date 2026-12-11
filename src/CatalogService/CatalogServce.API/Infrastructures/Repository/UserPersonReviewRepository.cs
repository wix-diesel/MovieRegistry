using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    /// <summary>
    /// ユーザーの人物レビュー（評価）に関するデータアクセスを提供するリポジトリ。
    /// </summary>
    public class UserPersonReviewRepository : IUserPersonReviewRepository
    {
        private readonly MovieDbContext _context;

        public UserPersonReviewRepository(MovieDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// 指定ユーザーの指定人物のレビューを取得します。存在しない場合は null を返します。
        /// </summary>
        public async Task<UserPersonReview?> GetAsync(Guid userId, long personId)
        {
            return await _context.UserPersonReviews
                .SingleOrDefaultAsync(r => r.UserId == userId && r.PersonId == personId)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// 指定ユーザーの複数人物のレビューを一括取得します。人物IDをキー、評価点数を値とする辞書を返します。
        /// </summary>
        public async Task<Dictionary<long, int>> GetByPersonIdsAsync(Guid userId, IEnumerable<long> personIds)
        {
            var personIdList = personIds.ToList();
            return await _context.UserPersonReviews
                .Where(r => r.UserId == userId && personIdList.Contains(r.PersonId))
                .ToDictionaryAsync(r => r.PersonId, r => r.Rating)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// レビューを追加または更新します（Upsert）。
        /// </summary>
        public async Task<UserPersonReview> UpsertAsync(UserPersonReview review)
        {
            var existing = await _context.UserPersonReviews
                .SingleOrDefaultAsync(r => r.UserId == review.UserId && r.PersonId == review.PersonId)
                .ConfigureAwait(false);

            if (existing == null)
            {
                _context.UserPersonReviews.Add(review);
            }
            else
            {
                existing.Rating = review.Rating;
                existing.InternalNote = review.InternalNote;
                existing.UpdatedAt = DateTime.UtcNow;
            }

            await _context.SaveChangesAsync().ConfigureAwait(false);
            return existing ?? review;
        }

        /// <summary>
        /// レビューを削除します。存在しない場合は何もしません。
        /// </summary>
        public async Task DeleteAsync(Guid userId, long personId)
        {
            var existing = await _context.UserPersonReviews
                .SingleOrDefaultAsync(r => r.UserId == userId && r.PersonId == personId)
                .ConfigureAwait(false);

            if (existing != null)
            {
                _context.UserPersonReviews.Remove(existing);
                await _context.SaveChangesAsync().ConfigureAwait(false);
            }
        }
    }
}
