using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    /// <summary>
    /// 外部リンク（<see cref="ExternalServiceId"/>）に関するデータアクセスを提供するリポジトリ。
    /// </summary>
    public class ExternalLinkRepository : IExternalLinkRepository
    {
        private readonly MovieDbContext _context;
        private readonly TimeProvider _timeProvider;

        public ExternalLinkRepository(MovieDbContext context, TimeProvider timeProvider)
        {
            _context = context;
            _timeProvider = timeProvider;
        }

        /// <summary>
        /// IMDb ID を持ち、かつ表示用の外部リンクを 1 つも持たない対象を取得します。
        /// 解決済みの判定に Wikidata ID を使わないのは、登録時に TMDB から Wikidata ID だけが
        /// 先に紐づくことがあり、それを解決済みとみなすと表示用リンクが永久に取得されなくなるためです。
        /// </summary>
        public async Task<List<WikidataLinkTarget>> GetUnresolvedTargetsAsync(
            WikidataTargetKind kind,
            int limit,
            CancellationToken cancellationToken)
        {
            if (limit <= 0)
            {
                return new List<WikidataLinkTarget>();
            }

            // 対象1件につき1行になるよう、IMDb ID と表示用リンクの有無をそれぞれ相関サブクエリで取り出す
            var query = kind == WikidataTargetKind.Movie
                ? _context.Movies.Select(m => new UnresolvedCandidate
                {
                    EntityId = m.Id,
                    ImdbId = m.ExternalIds
                        .Where(e => e.Provider == ExternalProvider.Imdb)
                        .Select(e => e.ExternalId)
                        .FirstOrDefault(),
                    HasDisplayLink = m.ExternalIds.Any(e =>
                        e.Provider == ExternalProvider.Wikipedia
                        || e.Provider == ExternalProvider.Allcinema
                        || e.Provider == ExternalProvider.AllMovie
                        || e.Provider == ExternalProvider.RottenTomatoes
                        || e.Provider == ExternalProvider.Metacritic)
                })
                : _context.Persons.Select(p => new UnresolvedCandidate
                {
                    EntityId = p.Id,
                    ImdbId = p.ExternalIds
                        .Where(e => e.Provider == ExternalProvider.Imdb)
                        .Select(e => e.ExternalId)
                        .FirstOrDefault(),
                    HasDisplayLink = p.ExternalIds.Any(e =>
                        e.Provider == ExternalProvider.Wikipedia
                        || e.Provider == ExternalProvider.Allcinema
                        || e.Provider == ExternalProvider.AllMovie
                        || e.Provider == ExternalProvider.RottenTomatoes
                        || e.Provider == ExternalProvider.Metacritic)
                });

            var candidates = await query
                .Where(x => x.ImdbId != null && x.ImdbId != string.Empty && !x.HasDisplayLink)
                .OrderBy(x => x.EntityId)
                .Take(limit)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return candidates
                .Select(x => new WikidataLinkTarget(x.EntityId, x.ImdbId!))
                .ToList();
        }

        /// <summary>
        /// 解決した外部リンクを追加または更新します。
        /// </summary>
        public async Task<ExternalLinkUpsertResult> UpsertLinksAsync(
            WikidataTargetKind kind,
            long entityId,
            IReadOnlyList<ResolvedExternalLink> links,
            CancellationToken cancellationToken)
        {
            var existingQuery = kind == WikidataTargetKind.Movie
                ? _context.ExternalIds.Where(e => e.MovieId == entityId)
                : _context.ExternalIds.Where(e => e.PersonId == entityId);

            var existing = await existingQuery
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var savedCount = 0;

            foreach (var link in links)
            {
                var current = existing.FirstOrDefault(e => e.Provider == link.Provider);

                if (current is null)
                {
                    var added = new ExternalServiceId
                    {
                        MovieId = kind == WikidataTargetKind.Movie ? entityId : null,
                        PersonId = kind == WikidataTargetKind.Person ? entityId : null,
                        Provider = link.Provider,
                        ExternalId = link.ExternalId,
                        Url = link.Url,
                        CreatedAt = now,
                        UpdatedAt = now
                    };

                    _context.ExternalIds.Add(added);
                    existing.Add(added);
                    savedCount++;
                    continue;
                }

                // 手動で登録された ID を上書きしないよう、値が変わらない場合は何もしない
                if (current.ExternalId == link.ExternalId && current.Url == link.Url)
                {
                    continue;
                }

                current.ExternalId = link.ExternalId;
                current.Url = link.Url;
                current.UpdatedAt = now;
                savedCount++;
            }

            if (savedCount > 0)
            {
                await _context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            return new ExternalLinkUpsertResult(savedCount, existing);
        }

        /// <summary>
        /// 未解決判定に必要な情報だけを取り出すための射影用の型。
        /// </summary>
        private sealed class UnresolvedCandidate
        {
            public long EntityId { get; init; }

            public string? ImdbId { get; init; }

            /// <summary>UI に表示するリンクを既に持っているか</summary>
            public bool HasDisplayLink { get; init; }
        }
    }
}
