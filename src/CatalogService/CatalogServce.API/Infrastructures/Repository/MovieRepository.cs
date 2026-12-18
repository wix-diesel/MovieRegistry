using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MovieRegistry.Catalog.API.Application.Common;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    /// <summary>
    /// 映画エンティティに対するリポジトリ実装。
    /// 基本的な CRUD 操作を非同期で提供します。
    /// </summary>
    public class MovieRepository : IMovieRepository
    {
        private readonly ILogger<MovieRepository> _logger;

        private readonly MovieDbContext _db;

        public MovieRepository(ILogger<MovieRepository> logger, MovieDbContext db)
        {
            _logger = logger;
            _db = db;
        }

        /// <summary>所有一括登録に必要な最小限の映画情報を取得します。外部サービスは呼び出しません。</summary>
        public Task<List<Movie>> GetOwnershipImportCandidatesAsync(long[] movieIds, string[] tmdbIds, string[] imdbIds)
        {
            return _db.Movies.AsNoTracking()
                .Where(m => movieIds.Contains(m.Id) || m.ExternalIds.Any(e =>
                    (e.Provider == ExternalProvider.Tmdb && tmdbIds.Contains(e.ExternalId)) ||
                    (e.Provider == ExternalProvider.Imdb && imdbIds.Contains(e.ExternalId))))
                .Select(m => new Movie
                {
                    Id = m.Id,
                    Title = m.Title,
                    ReleasedDate = m.ReleasedDate,
                    ExternalIds = m.ExternalIds.Where(e =>
                        e.Provider == ExternalProvider.Tmdb || e.Provider == ExternalProvider.Imdb).ToList(),
                })
                .ToListAsync();
        }

        /// <summary>
        /// 映画を範囲指定で取得します。関連エンティティも読み込みます。
        /// </summary>
        /// <param name="skip">スキップ件数。既定値 0。</param>
        /// <param name="take">取得最大件数。既定値 50。</param>
        /// <param name="sortBy">ソート基準フィールド。title または releasedDate。</param>
        /// <param name="sortOrder">ソート順序。asc または desc。</param>
        /// <param name="genreId">ジャンルIDでのフィルタ。null の場合はフィルタしない。</param>
        /// <param name="seriesId">シリーズIDでのフィルタ。null の場合はフィルタしない。</param>
        /// <param name="userId">reviewScore ソート・所有/Wishlist フィルタ用ユーザーID。</param>
        /// <param name="ownedOnly">true の場合、userId が所有している映画のみに絞り込む。</param>
        /// <param name="wishlistOnly">true の場合、userId が Wishlist に登録している映画のみに絞り込む。</param>
        /// <param name="tagId">タグIDでのフィルタ。null の場合はフィルタしない。</param>
        public async Task<PagedResult<Movie>> GetMoviesAsync(int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, int? genreId = null, int? seriesId = null, Guid? userId = null, bool ownedOnly = false, bool wishlistOnly = false, long? tagId = null)
        {
            _logger.LogDebug("GetMoviesAsync called with skip={Skip} take={Take} sortBy={SortBy} sortOrder={SortOrder} genreId={GenreId} seriesId={SeriesId} ownedOnly={OwnedOnly} wishlistOnly={WishlistOnly} tagId={TagId}",
                skip, take, sortBy, sortOrder, genreId, seriesId, ownedOnly, wishlistOnly, tagId);

            var filterQuery = _db.Movies.AsNoTracking();

            if (genreId.HasValue)
            {
                filterQuery = filterQuery.Where(m => m.Genres.Any(g => g.Id == genreId.Value));
            }

            if (seriesId.HasValue)
            {
                filterQuery = filterQuery.Where(m => m.Series.Any(s => s.Id == seriesId.Value));
            }

            return await ReadMoviePageAsync(filterQuery, skip, take, sortBy, sortOrder, userId, ownedOnly, wishlistOnly, tagId, seriesId).ConfigureAwait(false);
        }

        private async Task<PagedResult<Movie>> ReadMoviePageAsync(
            IQueryable<Movie> filterQuery, int skip, int take, string? sortBy, string? sortOrder,
            Guid? userId, bool ownedOnly, bool wishlistOnly, long? tagId, int? seriesId = null)
        {
            if (tagId.HasValue)
            {
                filterQuery = filterQuery.Where(m => m.Tags.Any(t => t.Id == tagId.Value));
            }

            if (ownedOnly && userId.HasValue)
            {
                var ownerUserId = userId.Value;
                filterQuery = filterQuery.Where(m => _db.UserMovieOwnerships.Any(o => o.UserId == ownerUserId && o.MovieId == m.Id));
            }

            if (wishlistOnly && userId.HasValue)
            {
                var wishlistUserId = userId.Value;
                filterQuery = filterQuery.Where(m => _db.UserMovieWishlists.Any(w => w.UserId == wishlistUserId && w.MovieId == m.Id));
            }

            var totalCount = await filterQuery.CountAsync().ConfigureAwait(false);

            // 関連コレクションを個別に読み込み、一覧の行数が組み合わせで増えることを防ぐ。
            IQueryable<Movie> dataQuery = filterQuery
                .AsSplitQuery()
                .Include(m => m.Genres)
                .Include(m => m.Images)
                .Include(m => m.ExternalReviewScores);

            // ソート処理
            if (!string.IsNullOrWhiteSpace(sortBy))
            {
                var normalizedSortBy = sortBy.ToLowerInvariant();
                var isDescending = sortOrder?.ToLowerInvariant() == "desc";

                if (normalizedSortBy == "title")
                {
                    // タイトルは非ユニークのため、Id でタイブレーク
                    dataQuery = isDescending
                        ? dataQuery.OrderByDescending(m => m.Title).ThenBy(m => m.Id)
                        : dataQuery.OrderBy(m => m.Title).ThenBy(m => m.Id);
                }
                else if (normalizedSortBy == "seriesorder" && seriesId.HasValue)
                {
                    dataQuery = dataQuery
                        .OrderBy(m => _db.MovieSeries
                            .Where(item => item.SeriesId == seriesId.Value && item.MovieId == m.Id)
                            .Select(item => item.DisplayOrder).FirstOrDefault() ?? int.MaxValue)
                        .ThenBy(m => m.ReleasedDate == DateOnly.MinValue ? int.MaxValue : m.ReleasedDate.Year)
                        .ThenBy(m => m.Title)
                        .ThenBy(m => m.Id);
                }
                else if (normalizedSortBy == "releaseddate")
                {
                    // 公開日は非ユニークのため、Id でタイブレーク
                    dataQuery = isDescending
                        ? dataQuery.OrderByDescending(m => m.ReleasedDate).ThenBy(m => m.Id)
                        : dataQuery.OrderBy(m => m.ReleasedDate).ThenBy(m => m.Id);
                }
                else if (normalizedSortBy == "id")
                {
                    dataQuery = isDescending
                        ? dataQuery.OrderByDescending(m => m.Id)
                        : dataQuery.OrderBy(m => m.Id);
                }
                else if (normalizedSortBy == "createdat")
                {
                    // CreatedAt は非ユニークのため、Id でタイブレーク
                    dataQuery = isDescending
                        ? dataQuery.OrderByDescending(m => m.CreatedAt).ThenBy(m => m.Id)
                        : dataQuery.OrderBy(m => m.CreatedAt).ThenBy(m => m.Id);
                }
                else if (normalizedSortBy == "reviewscore" && userId.HasValue)
                {
                    // レビュースコアでソート：未評価（レビューなし）は末尾に配置する。
                    // COALESCE を利用して単一の相関サブクエリに集約する。
                    // - 降順: 未評価を 0 に置換 → DESC で 10,9,...,1,0（未評価最後）
                    // - 昇順: 未評価を 11 に置換 → ASC で 1,2,...,10,11（未評価最後）
                    var uid = userId.Value;
                    dataQuery = isDescending
                        ? dataQuery
                            .OrderByDescending(m => _db.UserMovieReviews
                                .Where(r => r.UserId == uid && r.MovieId == m.Id)
                                .Select(r => (int?)r.Rating).FirstOrDefault() ?? 0)
                            .ThenBy(m => m.Id)
                        : dataQuery
                            .OrderBy(m => _db.UserMovieReviews
                                .Where(r => r.UserId == uid && r.MovieId == m.Id)
                                .Select(r => (int?)r.Rating).FirstOrDefault() ?? 11)
                            .ThenBy(m => m.Id);
                }
                else if (normalizedSortBy == "wishlistedat" && wishlistOnly && userId.HasValue)
                {
                    // Wishlist 登録日時でソート（wishlistOnly=true のときのみ有効）
                    var uid = userId.Value;
                    dataQuery = isDescending
                        ? dataQuery
                            .OrderByDescending(m => _db.UserMovieWishlists
                                .Where(w => w.UserId == uid && w.MovieId == m.Id)
                                .Select(w => (DateTime?)w.CreatedAt).FirstOrDefault())
                            .ThenBy(m => m.Id)
                        : dataQuery
                            .OrderBy(m => _db.UserMovieWishlists
                                .Where(w => w.UserId == uid && w.MovieId == m.Id)
                                .Select(w => (DateTime?)w.CreatedAt).FirstOrDefault())
                            .ThenBy(m => m.Id);
                }
                else
                {
                    _logger.LogWarning("Invalid sortBy parameter '{SortBy}' specified. Falling back to default sort by Id.", sortBy);
                    dataQuery = dataQuery.OrderBy(m => m.Id);
                }
            }
            else
            {
                // デフォルトソート（Id 昇順）
                dataQuery = dataQuery.OrderBy(m => m.Id);
            }

            var movies = await dataQuery
                .Skip(skip)
                .Take(take)
                .ToListAsync()
                .ConfigureAwait(false);

            return new PagedResult<Movie> { Items = movies, TotalCount = totalCount };
        }

        /// <summary>
        /// 指定 ID の映画を取得します。見つからない場合は例外を投げます。
        /// </summary>
        /// <param name="id">映画の ID。</param>
        public async Task<Movie> GetMovieByIdAsync(long id)
        {
            _logger.LogDebug("GetMovieByIdAsync called with id={Id}", id);

            var movie = await ApplyFullDetailIncludes(_db.Movies
                .AsNoTracking()
                .AsSplitQuery())
                .FirstOrDefaultAsync(m => m.Id == id)
                .ConfigureAwait(false);

            if (movie == null)
            {
                _logger.LogWarning("Movie with id {Id} not found", id);
                throw new KeyNotFoundException($"指定された映画 (Id={id}) は存在しません。");
            }

            return movie;
        }

        /// <summary>
        /// 指定 ID の映画のコア詳細を取得します。外部レビュースコアと配信情報は含めません。
        /// </summary>
        public async Task<Movie> GetMovieCoreByIdAsync(long id)
        {
            _logger.LogDebug("GetMovieCoreByIdAsync called with id={Id}", id);

            var movie = await ApplyCoreDetailIncludes(_db.Movies
                .AsNoTracking()
                .AsSplitQuery())
                .FirstOrDefaultAsync(m => m.Id == id)
                .ConfigureAwait(false);

            if (movie == null)
            {
                _logger.LogWarning("Movie with id {Id} not found", id);
                throw new InvalidOperationException($"指定された映画 (Id={id}) は存在しません。");
            }

            return movie;
        }

        /// <summary>
        /// 指定 ID の映画に紐づく外部レビュースコアだけを取得します。
        /// </summary>
        public async Task<IReadOnlyList<MovieReviewScore>> GetMovieReviewScoresByIdAsync(long id)
        {
            _logger.LogDebug("GetMovieReviewScoresByIdAsync called with id={Id}", id);

            var exists = await _db.Movies
                .AsNoTracking()
                .AnyAsync(m => m.Id == id)
                .ConfigureAwait(false);

            if (!exists)
            {
                _logger.LogWarning("Movie with id {Id} not found", id);
                throw new InvalidOperationException($"指定された映画 (Id={id}) は存在しません。");
            }

            return await _db.MovieReviewScores
                .AsNoTracking()
                .Where(score => score.MovieId == id)
                .ToListAsync()
                .ConfigureAwait(false);
        }

        /// <summary>
        /// 指定 ID の映画に紐づく配信情報だけを取得します。
        /// </summary>
        public async Task<MovieWatchProviderSnapshot> GetMovieWatchProvidersByIdAsync(long id)
        {
            _logger.LogDebug("GetMovieWatchProvidersByIdAsync called with id={Id}", id);

            var exists = await _db.Movies
                .AsNoTracking()
                .AnyAsync(m => m.Id == id)
                .ConfigureAwait(false);

            if (!exists)
            {
                _logger.LogWarning("Movie with id {Id} not found", id);
                throw new InvalidOperationException($"指定された映画 (Id={id}) は存在しません。");
            }

            var watchProviders = await _db.MovieWatchProviders
                .AsNoTracking()
                .Where(provider => provider.MovieId == id)
                .ToListAsync()
                .ConfigureAwait(false);

            var watchProviderState = await _db.MovieWatchProviderStates
                .AsNoTracking()
                .FirstOrDefaultAsync(state => state.MovieId == id)
                .ConfigureAwait(false);

            return new MovieWatchProviderSnapshot
            {
                WatchProviders = watchProviders,
                WatchProviderState = watchProviderState,
            };
        }

        private static IQueryable<Movie> ApplyCoreDetailIncludes(IQueryable<Movie> query)
        {
            return query
                .Include(m => m.Genres)
                .Include(m => m.Series)
                .Include(m => m.Tags)
                .Include(m => m.Images)
                .Include(m => m.ExternalIds)
                .Include(m => m.Credits)
                    .ThenInclude(c => c.Person)
                        .ThenInclude(p => p.Images)
                .Include(m => m.ProductionCompanies);
        }

        private static IQueryable<Movie> ApplyFullDetailIncludes(IQueryable<Movie> query)
        {
            return ApplyCoreDetailIncludes(query)
                .Include(m => m.ExternalReviewScores)
                .Include(m => m.WatchProviders)
                .Include(m => m.WatchProviderState);
        }

        /// <summary>
        /// 新しい映画を追加して、保存後のエンティティを返します。
        /// 既存の関連エンティティ（Series/Genre/Tag/Image 等）が含まれる場合、
        /// 明示的な挿入を防ぐためにそれらをコンテキストに Attach（Unchanged）します。
        /// </summary>
        /// <param name="movie">追加する映画エンティティ。</param>
        public async Task<Movie> AddMovieAsync(Movie movie)
        {
            if (movie == null) throw new ArgumentNullException(nameof(movie));

            _logger.LogInformation("Adding new movie title={Title})", movie.Title);

            // 既存の関連エンティティについては Attach して Unchanged にする。
            // これをしないと、EF がそれらを新規追加（INSERT）として扱い、
            // IDENTITY 列へ明示的な値を挿入しようとして DB エラーになることがある。
            if (movie.Series != null)
            {
                foreach (var series in movie.Series)
                {
                    if (series != null && series.Id != 0)
                    {
                        _db.Entry(series).State = EntityState.Unchanged;
                    }
                }
            }

            if (movie.Genres != null)
            {
                foreach (var genre in movie.Genres)
                {
                    if (genre != null && genre.Id != 0)
                    {
                        _db.Entry(genre).State = EntityState.Unchanged;
                    }
                }
            }

            if (movie.Tags != null)
            {
                foreach (var tag in movie.Tags)
                {
                    if (tag != null && tag.Id != 0)
                    {
                        _db.Entry(tag).State = EntityState.Unchanged;
                    }
                }
            }

            if (movie.Images != null)
            {
                foreach (var img in movie.Images)
                {
                    if (img != null && img.Id != 0)
                    {
                        _db.Entry(img).State = EntityState.Unchanged;
                    }
                }
            }

            // Credits 内の Person 等も既存の場合は Attach しておく
            if (movie.Credits != null)
            {
                foreach (var credit in movie.Credits)
                {
                    if (credit?.Person != null && credit.Person.Id != 0)
                    {
                        _db.Entry(credit.Person).State = EntityState.Unchanged;
                    }
                }
            }

            await _db.Movies.AddAsync(movie).ConfigureAwait(false);
            await _db.SaveChangesAsync().ConfigureAwait(false);

            _logger.LogInformation("Added movie with id={Id}", movie.Id);
            return movie;
        }

        /// <summary>
        /// 既存の映画を更新して、更新後のエンティティを返します。
        /// </summary>
        /// <param name="movie">更新内容を含む映画エンティティ。</param>
        public async Task<Movie> UpdateMovieAsync(Movie movie)
        {
            if (movie == null) throw new ArgumentNullException(nameof(movie));

            _logger.LogInformation("Updating movie id={Id}", movie.Id);

            movie.UpdatedAt = DateTime.UtcNow;

            // 簡潔性のため Update を使用。ただし、関連コレクションの部分的な更新が必要な場合は
            // 呼び出し側で正しく差分を反映するか、ここでより詳しいマージ処理を実装してください。
            _db.Movies.Update(movie);
            await _db.SaveChangesAsync().ConfigureAwait(false);

            _logger.LogInformation("Updated movie id={Id}", movie.Id);
            return movie;
        }

        /// <summary>
        /// 指定 ID の映画を削除します。該当がない場合は何もしません。
        /// </summary>
        /// <param name="id">削除する映画の ID。</param>
        public async Task DeleteMovieAsync(long id)
        {
            _logger.LogInformation("Deleting movie id={Id}", id);

            var movie = await _db.Movies.FindAsync(id).ConfigureAwait(false);
            if (movie is null)
            {
                _logger.LogWarning("Attempted to delete movie id={Id} but it does not exist", id);
                return;
            }

            _db.Movies.Remove(movie);
            await _db.SaveChangesAsync().ConfigureAwait(false);

            _logger.LogInformation("Deleted movie id={Id}", id);
        }

        /// <summary>
        /// 映画とジャンルの関連を最新版に保ちます。
        /// </summary>
        public async Task SetMovieGenresAsync(long movieId, IEnumerable<int> genreIds)
        {
            var existing = _db.MovieGenres.Where(mg => mg.MovieId == movieId);
            _db.MovieGenres.RemoveRange(existing);

            var normalized = genreIds
                .Where(id => id != 0)
                .Distinct()
                .Select(id => new MovieGenre { MovieId = movieId, GenreId = id })
                .ToList();

            if (normalized.Count > 0)
            {
                await _db.MovieGenres.AddRangeAsync(normalized).ConfigureAwait(false);
            }

            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 映画とシリーズとの関連を最新化します。
        /// </summary>
        public async Task SetMovieSeriesAsync(long movieId, IEnumerable<int> seriesIds)
        {
            var existing = await _db.MovieSeries.Where(ms => ms.MovieId == movieId)
                .ToListAsync().ConfigureAwait(false);
            var requestedIds = seriesIds.Where(id => id != 0).ToHashSet();
            var existingIds = existing.Select(item => item.SeriesId).ToHashSet();

            _db.MovieSeries.RemoveRange(existing.Where(item => !requestedIds.Contains(item.SeriesId)));
            _db.MovieSeries.AddRange(requestedIds.Except(existingIds)
                .Select(id => new MovieSeries { MovieId = movieId, SeriesId = id }));

            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 映画とタグとの関連を最新化します。
        /// </summary>
        public async Task SetMovieTagsAsync(long movieId, IEnumerable<long> tagIds)
        {
            var existing = _db.MovieTags.Where(mt => mt.MovieId == movieId);
            _db.MovieTags.RemoveRange(existing);

            var normalized = tagIds
                .Where(id => id != 0)
                .Distinct()
                .Select(id => new MovieTag { MovieId = movieId, TagId = id })
                .ToList();

            if (normalized.Count > 0)
            {
                await _db.MovieTags.AddRangeAsync(normalized).ConfigureAwait(false);
            }

            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 映画と制作会社との関連を最新化します。
        /// </summary>
        public async Task SetMovieProductionCompaniesAsync(long movieId, IEnumerable<int> productionCompanyIds)
        {
            var existing = _db.MovieProductionCompanies.Where(mp => mp.MovieId == movieId);
            _db.MovieProductionCompanies.RemoveRange(existing);

            var normalized = productionCompanyIds
                .Where(id => id != 0)
                .Distinct()
                .Select(id => new MovieProductionCompany { MovieId = movieId, ProductionCompanyId = id })
                .ToList();

            if (normalized.Count > 0)
            {
                await _db.MovieProductionCompanies.AddRangeAsync(normalized).ConfigureAwait(false);
            }

            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 映画の画像を指定された内容で置き換えます（既存を削除して新規を挿入）。
        /// </summary>
        public async Task SetMovieImagesAsync(long movieId, IEnumerable<Image> images)
        {
            var existing = _db.Images.Where(i => i.MovieId == movieId);
            _db.Images.RemoveRange(existing);

            var list = images.ToList();
            foreach (var image in list)
            {
                image.Id = 0;
                image.MovieId = movieId;
                image.PersonId = null;
            }

            if (list.Count > 0)
            {
                await _db.Images.AddRangeAsync(list).ConfigureAwait(false);
            }

            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 映画の外部IDを指定された内容で置き換えます（既存を削除して新規を挿入）。
        /// </summary>
        public async Task SetMovieExternalIdsAsync(long movieId, IEnumerable<ExternalServiceId> externalIds)
        {
            var existing = _db.ExternalIds.Where(e => e.MovieId == movieId);
            _db.ExternalIds.RemoveRange(existing);

            var list = externalIds.ToList();
            foreach (var externalId in list)
            {
                externalId.Id = 0;
                externalId.MovieId = movieId;
                externalId.PersonId = null;
            }

            if (list.Count > 0)
            {
                await _db.ExternalIds.AddRangeAsync(list).ConfigureAwait(false);
            }

            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 映画のクレジットを指定された内容で置き換えます（既存を削除して新規を挿入）。
        /// 同一キー {PersonId, Role} を持つ重複は除去します。
        /// </summary>
        public async Task SetMovieCreditsAsync(long movieId, IEnumerable<MovieCredit> credits)
        {
            // 複合主キー (MovieId, PersonId, Role) のため、削除と挿入は別々の SaveChanges で実行する。
            // 同一キーの削除済みエンティティと新規エンティティを同時にトラッキングすると競合するため。
            var existing = await _db.MovieCredits.Where(c => c.MovieId == movieId).ToListAsync().ConfigureAwait(false);
            _db.MovieCredits.RemoveRange(existing);
            await _db.SaveChangesAsync().ConfigureAwait(false);

            var normalized = credits
                .GroupBy(c => (c.PersonId, c.Role))
                .Select(g => g.First())
                .ToList();
            foreach (var credit in normalized)
            {
                credit.MovieId = movieId;
                credit.Movie = null!;
                credit.Person = null!;
            }

            if (normalized.Count > 0)
            {
                await _db.MovieCredits.AddRangeAsync(normalized).ConfigureAwait(false);
                await _db.SaveChangesAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// タイトル（原題または邦題）で映画を検索します。部分一致で検索します。ヒット件数も同時に返します。
        /// </summary>
        /// <param name="query">検索クエリ</param>
        /// <param name="skip">スキップする件数（オフセット）。既定値は 0。</param>
        /// <param name="take">取得する最大件数。既定値は 50。</param>
        /// <param name="tagId">タグIDでのフィルタ。null の場合はフィルタしない。</param>
        public async Task<PagedResult<Movie>> SearchMoviesByTitleAsync(string query, int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, Guid? userId = null, bool ownedOnly = false, bool wishlistOnly = false, long? tagId = null)
        {
            _logger.LogDebug("SearchMoviesByTitleAsync called with query={Query}, skip={Skip}, take={Take}, sortBy={SortBy}, sortOrder={SortOrder}, ownedOnly={OwnedOnly}, wishlistOnly={WishlistOnly}, tagId={TagId}", query, skip, take, sortBy, sortOrder, ownedOnly, wishlistOnly, tagId);

            if (string.IsNullOrWhiteSpace(query))
            {
                return new PagedResult<Movie> { Items = new List<Movie>(), TotalCount = 0 };
            }

            if (skip < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(skip), "Skip parameter must be non-negative.");
            }

            if (take <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(take), "Take parameter must be positive.");
            }

            // 空白区切りで複数キーワードが入力された場合は AND 検索とする（各キーワードが Title または OriginalTitle のいずれかに含まれること）
            var keywords = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

            var filterQuery = _db.Movies.AsNoTracking();
            foreach (var keyword in keywords)
            {
                filterQuery = filterQuery.Where(m => m.OriginalTitle.Contains(keyword) || m.Title.Contains(keyword));
            }

            return await ReadMoviePageAsync(filterQuery, skip, take, sortBy, sortOrder, userId, ownedOnly, wishlistOnly, tagId).ConfigureAwait(false);
        }

        /// <summary>
        /// 外部プロバイダーIDを使用して映画を取得します。見つからない場合は例外を投げます。
        /// </summary>
        /// <param name="provider">外部プロバイダー（例：Tmdb, Imdb）</param>
        /// <param name="externalId">外部サービス側のID</param>
        public async Task<Movie> GetMovieByExternalIdAsync(ExternalProvider provider, string externalId)
        {
            _logger.LogDebug("GetMovieByExternalIdAsync called with provider={Provider} externalId={ExternalId}", 
                provider, externalId);

            var movie = await ApplyFullDetailIncludes(_db.Movies
                .AsNoTracking()
                .AsSplitQuery())
                .Where(m => m.ExternalIds.Any(e => e.Provider == provider && e.ExternalId == externalId))
                .FirstOrDefaultAsync()
                .ConfigureAwait(false);

            if (movie is null)
            {
                _logger.LogWarning("Movie not found with provider={Provider} externalId={ExternalId}", 
                    provider, externalId);
                throw new InvalidOperationException($"Movie not found with provider={provider} and externalId={externalId}");
            }

            _logger.LogDebug("Found movie id={Id} with provider={Provider} externalId={ExternalId}", 
                movie.Id, provider, externalId);
            return movie;
        }

        /// <summary>
        /// 複数の外部IDに対応する映画の内部IDを単一クエリで一括取得します。
        /// 戻り値は「外部ID → 映画内部ID」のマッピングです。見つからなかった外部IDはマッピングに含まれません。
        /// </summary>
        public async Task<Dictionary<string, long>> GetMovieIdsByExternalIdsAsync(ExternalProvider provider, IEnumerable<string> externalIds)
        {
            var idList = externalIds.ToList();

            var matches = await _db.ExternalIds
                .Where(e => e.Provider == provider && idList.Contains(e.ExternalId) && e.MovieId != null)
                .Select(e => new { e.ExternalId, MovieId = e.MovieId!.Value })
                .ToListAsync()
                .ConfigureAwait(false);

            // 同一外部IDが複数映画に紐づいている場合は最初の一件を採用する
            return matches
                .GroupBy(e => e.ExternalId)
                .ToDictionary(g => g.Key, g => g.First().MovieId);
        }

        /// <summary>
        /// 指定 ID の人物が存在するかを確認します。
        /// </summary>
        public async Task<bool> PersonExistsAsync(long personId)
        {
            return await _db.Persons
                .AsNoTracking()
                .AnyAsync(p => p.Id == personId)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// 映画にクレジットを1件追加します。
        /// </summary>
        public async Task AddCreditAsync(MovieCredit credit)
        {
            if (credit == null) throw new ArgumentNullException(nameof(credit));

            _logger.LogInformation("Adding credit movieId={MovieId} personId={PersonId} role={Role}",
                credit.MovieId, credit.PersonId, credit.Role);

            await _db.MovieCredits.AddAsync(credit).ConfigureAwait(false);
            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 複合キー（MovieId, PersonId, Role）で特定したクレジットを削除します。
        /// 削除した場合は true、存在しない場合は false を返します。
        /// </summary>
        public async Task<bool> RemoveCreditAsync(long movieId, long personId, CreditRole role)
        {
            var credit = await _db.MovieCredits
                .FirstOrDefaultAsync(c => c.MovieId == movieId && c.PersonId == personId && c.Role == role)
                .ConfigureAwait(false);

            if (credit is null)
            {
                _logger.LogWarning("Credit not found movieId={MovieId} personId={PersonId} role={Role}",
                    movieId, personId, role);
                return false;
            }

            _db.MovieCredits.Remove(credit);
            await _db.SaveChangesAsync().ConfigureAwait(false);

            _logger.LogInformation("Removed credit movieId={MovieId} personId={PersonId} role={Role}",
                movieId, personId, role);
            return true;
        }

        /// <summary>
        /// 映画に外部サービスIDを1件追加します。
        /// </summary>
        public async Task AddExternalIdAsync(ExternalServiceId externalServiceId)
        {
            if (externalServiceId == null) throw new ArgumentNullException(nameof(externalServiceId));

            _logger.LogInformation("Adding external id movieId={MovieId} provider={Provider} externalId={ExternalId}",
                externalServiceId.MovieId, externalServiceId.Provider, externalServiceId.ExternalId);

            await _db.ExternalIds.AddAsync(externalServiceId).ConfigureAwait(false);
            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 指定した映画に紐付く外部サービスIDを削除します。
        /// 削除した場合は true、存在しないか映画に紐付かない場合は false を返します。
        /// </summary>
        public async Task<bool> RemoveExternalIdAsync(long movieId, long externalServiceIdId)
        {
            var externalId = await _db.ExternalIds
                .FirstOrDefaultAsync(e => e.Id == externalServiceIdId && e.MovieId == movieId)
                .ConfigureAwait(false);

            if (externalId is null)
            {
                _logger.LogWarning("External id not found movieId={MovieId} externalServiceIdId={ExternalServiceIdId}",
                    movieId, externalServiceIdId);
                return false;
            }

            _db.ExternalIds.Remove(externalId);
            await _db.SaveChangesAsync().ConfigureAwait(false);

            _logger.LogInformation("Removed external id movieId={MovieId} externalServiceIdId={ExternalServiceIdId}",
                movieId, externalServiceIdId);
            return true;
        }

        /// <summary>
        /// 指定した映画に画像レコードを作成します（Path は後から更新します）。
        /// </summary>
        public async Task<Image> CreateMovieImageAsync(long movieId, ImageSource source, string? description = null)
        {
            var movie = await _db.Movies.FindAsync(movieId).ConfigureAwait(false);
            if (movie is null)
            {
                throw new KeyNotFoundException($"Movie not found with id={movieId}");
            }

            var image = new Image
            {
                Path = string.Empty,
                MovieId = movieId,
                Source = source,
                Description = description,
            };
            await _db.Images.AddAsync(image).ConfigureAwait(false);
            await _db.SaveChangesAsync().ConfigureAwait(false);
            return image;
        }

        /// <summary>
        /// 指定した画像レコードの Path を更新します。
        /// </summary>
        public async Task UpdateImagePathAsync(long imageId, string path)
        {
            var image = await _db.Images.FindAsync(imageId).ConfigureAwait(false);
            if (image is null)
            {
                throw new KeyNotFoundException($"Image not found with id={imageId}");
            }

            image.Path = path;
            image.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 指定した画像レコードの Description（種別）を更新します。
        /// </summary>
        public async Task UpdateImageDescriptionAsync(long imageId, string? description)
        {
            var image = await _db.Images.FindAsync(imageId).ConfigureAwait(false);
            if (image is null)
            {
                throw new KeyNotFoundException($"Image not found with id={imageId}");
            }

            image.Description = description;
            image.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 指定した映画に紐付く画像を取得します。存在しないか映画に紐付かない場合は null を返します。
        /// </summary>
        public async Task<Image?> GetMovieImageByIdAsync(long movieId, long imageId)
        {
            return await _db.Images
                .FirstOrDefaultAsync(i => i.Id == imageId && i.MovieId == movieId)
                .ConfigureAwait(false);
        }

        /// <summary>
        /// 指定した画像レコードを削除します。
        /// </summary>
        public async Task DeleteImageByIdAsync(long imageId)
        {
            var image = await _db.Images.FindAsync(imageId).ConfigureAwait(false);
            if (image is null)
            {
                return;
            }

            _db.Images.Remove(image);
            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 指定した映画に紐付く外部サービスID一覧を取得します。
        /// </summary>
        public async Task<List<ExternalServiceId>> GetExternalIdsByMovieIdAsync(long movieId)
        {
            return await _db.ExternalIds
                .AsNoTracking()
                .Where(e => e.MovieId == movieId)
                .ToListAsync()
                .ConfigureAwait(false);
        }
    }
}
