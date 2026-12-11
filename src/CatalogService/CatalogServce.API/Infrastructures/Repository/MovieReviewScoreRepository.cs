using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    /// <summary>
    /// 外部サービスのレビュースコアに関するデータアクセスを提供するリポジトリ。
    /// </summary>
    public class MovieReviewScoreRepository : IMovieReviewScoreRepository
    {
        private readonly MovieDbContext _context;

        public MovieReviewScoreRepository(MovieDbContext context)
        {
            _context = context;
        }

        /// <summary>
        /// 指定提供元の外部 ID を持ち、かつスコア未取得または最終取得日時が期限切れの映画を取得します。
        /// 最終取得日時の昇順（未取得を先頭）で最大 <paramref name="limit"/> 件を返します。
        /// </summary>
        public async Task<List<ReviewScoreTarget>> GetStaleTargetsAsync(ExternalProvider provider, DateTime threshold, int limit, CancellationToken cancellationToken)
        {
            if (limit <= 0)
            {
                return new List<ReviewScoreTarget>();
            }

            // 映画1件につき1行になるよう、外部 ID とスコアの最終取得日時をそれぞれ相関サブクエリで取り出す
            var candidates = await _context.Movies
                .Select(m => new
                {
                    MovieId = m.Id,
                    ExternalId = m.ExternalIds
                        .Where(e => e.Provider == provider)
                        .Select(e => e.ExternalId)
                        .FirstOrDefault(),
                    FetchedAt = m.ExternalReviewScores
                        .Where(s => s.Provider == provider)
                        .Select(s => (DateTime?)s.FetchedAt)
                        .FirstOrDefault()
                })
                .Where(x => x.ExternalId != null && x.ExternalId != string.Empty
                    && (x.FetchedAt == null || x.FetchedAt <= threshold))
                // 未取得（null）が昇順の先頭に来るため、進捗が自然に引き継がれる
                .OrderBy(x => x.FetchedAt)
                .ThenBy(x => x.MovieId)
                .Take(limit)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return candidates
                .Select(x => new ReviewScoreTarget(x.MovieId, x.ExternalId!))
                .ToList();
        }

        /// <summary>
        /// スコアを追加または更新します。戻り値はスコアまたは投票数が変化したかどうかです。
        /// </summary>
        public async Task<bool> UpsertAsync(long movieId, ExternalProvider provider, decimal score, int voteCount, DateTime fetchedAt, CancellationToken cancellationToken)
        {
            var existing = await _context.MovieReviewScores
                .SingleOrDefaultAsync(s => s.MovieId == movieId && s.Provider == provider, cancellationToken)
                .ConfigureAwait(false);

            if (existing is null)
            {
                _context.MovieReviewScores.Add(new MovieReviewScore
                {
                    MovieId = movieId,
                    Provider = provider,
                    Score = score,
                    VoteCount = voteCount,
                    FetchedAt = fetchedAt
                });

                try
                {
                    await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return true;
                }
                catch (DbUpdateException)
                {
                    // 複数レプリカの同時実行で先に行が作られた場合は、追加を取り消して更新に切り替える
                    _context.ChangeTracker.Clear();
                    return await UpdateExistingAsync(movieId, provider, score, voteCount, fetchedAt, cancellationToken).ConfigureAwait(false);
                }
            }

            var changed = existing.Score != score || existing.VoteCount != voteCount;
            existing.Score = score;
            existing.VoteCount = voteCount;
            existing.FetchedAt = fetchedAt;
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return changed;
        }

        /// <summary>
        /// 既存行を再読み込みして更新します。行が見つからない場合は false を返します。
        /// </summary>
        private async Task<bool> UpdateExistingAsync(long movieId, ExternalProvider provider, decimal score, int voteCount, DateTime fetchedAt, CancellationToken cancellationToken)
        {
            var reloaded = await _context.MovieReviewScores
                .SingleOrDefaultAsync(s => s.MovieId == movieId && s.Provider == provider, cancellationToken)
                .ConfigureAwait(false);

            if (reloaded is null)
            {
                return false;
            }

            var changed = reloaded.Score != score || reloaded.VoteCount != voteCount;
            reloaded.Score = score;
            reloaded.VoteCount = voteCount;
            reloaded.FetchedAt = fetchedAt;
            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return changed;
        }
    }
}
