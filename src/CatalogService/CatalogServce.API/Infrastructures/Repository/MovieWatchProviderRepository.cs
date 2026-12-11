using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    /// <summary>
    /// 配信情報に関するデータアクセスを提供するリポジトリ。
    /// 配信サービス行は映画単位で全置換するため、削除・挿入・状態行の更新を 1 トランザクションで確定する。
    /// </summary>
    public class MovieWatchProviderRepository : IMovieWatchProviderRepository
    {
        private readonly MovieDbContext _context;

        public MovieWatchProviderRepository(MovieDbContext context)
        {
            _context = context;
        }

        /// <inheritdoc />
        public async Task<List<WatchProviderTarget>> GetStaleTargetsAsync(DateTime threshold, int limit, CancellationToken cancellationToken)
        {
            if (limit <= 0)
            {
                return new List<WatchProviderTarget>();
            }

            // 映画1件につき1行になるよう、TMDB の外部 ID と最終試行日時をそれぞれ相関サブクエリで取り出す
            var candidates = await _context.Movies
                .Select(m => new
                {
                    MovieId = m.Id,
                    ExternalId = m.ExternalIds
                        .Where(e => e.Provider == ExternalProvider.Tmdb)
                        .Select(e => e.ExternalId)
                        .FirstOrDefault(),
                    AttemptedAt = m.WatchProviderState == null ? (DateTime?)null : m.WatchProviderState.AttemptedAt
                })
                .Where(x => x.ExternalId != null && x.ExternalId != string.Empty
                    && (x.AttemptedAt == null || x.AttemptedAt <= threshold))
                // 未試行（null）が昇順の先頭に来るため、進捗が自然に引き継がれる
                .OrderBy(x => x.AttemptedAt)
                .ThenBy(x => x.MovieId)
                .Take(limit)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return candidates
                .Select(x => new WatchProviderTarget(x.MovieId, x.ExternalId!))
                .ToList();
        }

        /// <inheritdoc />
        public async Task<WatchProviderTarget?> GetTargetAsync(long movieId, CancellationToken cancellationToken)
        {
            var externalId = await _context.Movies
                .Where(m => m.Id == movieId)
                .SelectMany(m => m.ExternalIds)
                .Where(e => e.Provider == ExternalProvider.Tmdb)
                .Select(e => e.ExternalId)
                .FirstOrDefaultAsync(cancellationToken)
                .ConfigureAwait(false);

            return string.IsNullOrWhiteSpace(externalId)
                ? null
                : new WatchProviderTarget(movieId, externalId);
        }

        /// <inheritdoc />
        public async Task<bool> ReplaceAsync(
            long movieId,
            IReadOnlyList<WatchProviderOffer> offers,
            string? watchPageUrl,
            DateTime fetchedAt,
            CancellationToken cancellationToken)
        {
            try
            {
                var existing = await _context.MovieWatchProviders
                    .Where(p => p.MovieId == movieId)
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);

                var state = await _context.MovieWatchProviderStates
                    .SingleOrDefaultAsync(s => s.MovieId == movieId, cancellationToken)
                    .ConfigureAwait(false);

                var changed = HasChanged(existing, state?.WatchPageUrl, offers, watchPageUrl);

                // 中間状態が残らないよう、削除・挿入・状態行の更新を 1 つのトランザクションで確定する。
                // ExecuteDeleteAsync は独立したトランザクションで即時実行されるため使わない
                await using var transaction = await _context.Database
                    .BeginTransactionAsync(cancellationToken)
                    .ConfigureAwait(false);

                // 主キーが同じ行は削除と追加を同時に追跡できないため、残る行は値を上書きする。
                // 保存後の内容が取得結果と完全に一致する点は全置換と同じ
                var existingByKey = existing.ToDictionary(p => (p.OfferType, p.TmdbProviderId));
                foreach (var offer in offers)
                {
                    if (existingByKey.Remove((offer.OfferType, offer.TmdbProviderId), out var row))
                    {
                        row.ProviderName = offer.ProviderName;
                        row.LogoPath = offer.LogoPath;
                        row.DisplayPriority = offer.DisplayPriority;
                        continue;
                    }

                    _context.MovieWatchProviders.Add(new MovieWatchProvider
                    {
                        MovieId = movieId,
                        OfferType = offer.OfferType,
                        TmdbProviderId = offer.TmdbProviderId,
                        ProviderName = offer.ProviderName,
                        LogoPath = offer.LogoPath,
                        DisplayPriority = offer.DisplayPriority,
                    });
                }

                // 取得結果に含まれなくなった行は削除する
                _context.MovieWatchProviders.RemoveRange(existingByKey.Values);

                if (state is null)
                {
                    _context.MovieWatchProviderStates.Add(new MovieWatchProviderState
                    {
                        MovieId = movieId,
                        FetchedAt = fetchedAt,
                        AttemptedAt = fetchedAt,
                        WatchPageUrl = watchPageUrl,
                    });
                }
                else
                {
                    state.FetchedAt = fetchedAt;
                    state.AttemptedAt = fetchedAt;
                    state.WatchPageUrl = watchPageUrl;
                }

                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

                return changed;
            }
            catch (DbUpdateException)
            {
                // 保存失敗後に変更トラッカーへ不整合な状態を残さない
                _context.ChangeTracker.Clear();
                throw;
            }
        }

        /// <inheritdoc />
        public async Task MarkAttemptedAsync(long movieId, DateTime attemptedAt, CancellationToken cancellationToken)
        {
            var state = await _context.MovieWatchProviderStates
                .SingleOrDefaultAsync(s => s.MovieId == movieId, cancellationToken)
                .ConfigureAwait(false);

            if (state is null)
            {
                // 一度も成功していないため FetchedAt は null のまま残す
                _context.MovieWatchProviderStates.Add(new MovieWatchProviderState
                {
                    MovieId = movieId,
                    FetchedAt = null,
                    AttemptedAt = attemptedAt,
                });
            }
            else
            {
                state.AttemptedAt = attemptedAt;
            }

            await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 置換の前後で保存内容が変化するかどうかを判定します。
        /// 詳細キャッシュの無効化を最小限にするため、変化がない場合は false を返します。
        /// </summary>
        private static bool HasChanged(
            IReadOnlyList<MovieWatchProvider> existing,
            string? existingWatchPageUrl,
            IReadOnlyList<WatchProviderOffer> offers,
            string? watchPageUrl)
        {
            if (!string.Equals(existingWatchPageUrl, watchPageUrl, StringComparison.Ordinal))
            {
                return true;
            }

            if (existing.Count != offers.Count)
            {
                return true;
            }

            var existingKeys = existing
                .Select(p => (p.OfferType, p.TmdbProviderId, p.ProviderName, p.LogoPath, p.DisplayPriority))
                .ToHashSet();

            return !offers
                .Select(o => (o.OfferType, o.TmdbProviderId, o.ProviderName, o.LogoPath, o.DisplayPriority))
                .All(existingKeys.Contains);
        }
    }
}
