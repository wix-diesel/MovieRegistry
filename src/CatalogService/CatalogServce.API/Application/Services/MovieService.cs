using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using DotNext;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Common;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// 映画に関する読み取り（Read）および作成・更新・削除（CRUD）処理を提供するサービスクラス。
    /// リポジトリ呼び出しで発生した例外は <see cref="DotNext.Result{T}"/> にラップして返します。
    /// </summary>
    public class MovieService : IMovieService
    {
        private readonly MovieDbContext _db;
        private readonly ILogger<MovieService> _logger;
        private readonly IMovieRepository _movieRepository;
        private readonly MovieMapper _mapper;
        private readonly IMovieCacheService _cache;
        private readonly IUserMovieOwnershipRepository _ownershipRepository;
        private readonly IUserMovieReviewRepository _reviewRepository;
        private readonly Infrastructures.Repository.TagRepository _tagRepository;
        private readonly MovieWatchProviderResolver _watchProviderResolver;
        private readonly IMovieWatchProviderQueue _watchProviderQueue;
        private readonly IOptions<MovieWatchProviderOptions> _watchProviderOptions;

        /// <summary>映画の保存と関連データの取得に必要なサービスを初期化します。</summary>
        public MovieService(MovieDbContext db, ILogger<MovieService> logger, IMovieRepository movieRepository, MovieMapper mapper, IMovieCacheService cache, IUserMovieOwnershipRepository ownershipRepository, IUserMovieReviewRepository reviewRepository, Infrastructures.Repository.TagRepository tagRepository, MovieWatchProviderResolver watchProviderResolver, IMovieWatchProviderQueue watchProviderQueue, IOptions<MovieWatchProviderOptions> watchProviderOptions)
        {
            _db = db;
            _logger = logger;
            _movieRepository = movieRepository;
            _mapper = mapper;
            _cache = cache;
            _ownershipRepository = ownershipRepository;
            _reviewRepository = reviewRepository;
            _tagRepository = tagRepository;
            _watchProviderResolver = watchProviderResolver;
            _watchProviderQueue = watchProviderQueue;
            _watchProviderOptions = watchProviderOptions;
        }


        private async Task SynchronizeMovieRelationsAsync(long movieId, IEnumerable<int> seriesIds, IEnumerable<long> tagIds, IEnumerable<int> genreIds, IEnumerable<int> productionCompanyIds)
        {
            await _movieRepository.SetMovieGenresAsync(movieId, genreIds).ConfigureAwait(false);
            await _movieRepository.SetMovieSeriesAsync(movieId, seriesIds).ConfigureAwait(false);
            await _movieRepository.SetMovieTagsAsync(movieId, tagIds).ConfigureAwait(false);
            await _movieRepository.SetMovieProductionCompaniesAsync(movieId, productionCompanyIds).ConfigureAwait(false);
        }

        /// <summary>
        /// クレジット入力 DTO を <see cref="MovieCredit"/> エンティティのリストに変換します。
        /// </summary>
        private static List<MovieCredit> MapCreditsToEntities(MovieCreditsInputDto credits)
        {
            var result = new List<MovieCredit>();
            foreach (var cast in credits.Cast)
            {
                result.Add(new MovieCredit { PersonId = cast.PersonId, Role = CreditRole.Cast, CharacterName = cast.CharacterName });
            }

            foreach (var crew in credits.Crew)
            {
                if (crew.Job == CreditRole.Cast)
                {
                    throw new ArgumentException("Cast role is not allowed in crew credits. Use the cast array instead.", nameof(credits));
                }
                result.Add(new MovieCredit { PersonId = crew.PersonId, Role = crew.Job, CharacterName = string.Empty });
            }

            return result;
        }

        /// <summary>
        /// 映画のサマリー一覧を取得します。
        /// 成功時は <see cref="Result{MoviesList}"/> に MoviesList（ページ情報・総件数・MovieSummaryDto リスト）を格納して返します。
        /// 失敗時は例外情報を含む Result を返します（例外はスローしません）。
        /// </summary>
        /// <param name="skip">スキップする件数（オフセット）。既定値は 0。</param>
        /// <param name="take">取得する最大件数。既定値は 50。</param>
        /// <param name="sortBy">ソート基準フィールド。title または releasedDate。</param>
        /// <param name="sortOrder">ソート順序。asc または desc。</param>
        /// <param name="genreId">ジャンルIDでのフィルタ。null の場合はフィルタしない。</param>
        /// <param name="seriesId">シリーズIDでのフィルタ。null の場合はフィルタしない。</param>
        /// <param name="userId">reviewScore ソート・所有情報付与用ユーザーID。null の場合はユーザー固有情報を付与しない。</param>
        /// <param name="ownedOnly">true の場合、userId が所有している映画のみに絞り込む。</param>
        /// <param name="wishlistOnly">true の場合、userId が Wishlist に登録している映画のみに絞り込む。</param>
        /// <param name="tagId">タグIDでのフィルタ。null の場合はフィルタしない。</param>
        public async Task<Result<MoviesList>> GetMoviesAsync(int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, int? genreId = null, int? seriesId = null, Guid? userId = null, bool ownedOnly = false, bool wishlistOnly = false, long? tagId = null)
        {
            try
            {
                var pagedResult = await _movieRepository.GetMoviesAsync(skip, take, sortBy, sortOrder, genreId, seriesId, userId, ownedOnly, wishlistOnly, tagId).ConfigureAwait(false);
                var dtos = pagedResult.Items.Select(m => MapToMovieSummaryDto(m)).ToList();
                await EnrichWithUserContextAsync(dtos, userId).ConfigureAwait(false);

                var page = take > 0 ? skip / take + 1 : 1;
                var totalPage = take > 0 ? Math.Max(1, (int)Math.Ceiling((double)pagedResult.TotalCount / take)) : 1;

                var moviesList = new MoviesList
                {
                    Page = page,
                    TotalPage = totalPage,
                    TotalResults = pagedResult.TotalCount,
                    Results = dtos,
                };
                return Result.FromValue(moviesList);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving movies (skip={Skip}, take={Take}, sortBy={SortBy}, sortOrder={SortOrder}, genreId={GenreId}, seriesId={SeriesId}, userId={UserId}, ownedOnly={OwnedOnly}).",
                    skip, take, sortBy, sortOrder, genreId, seriesId, userId, ownedOnly);
                return Result.FromException<MoviesList>(ex);
            }
        }

        /// <summary>
        /// 指定 ID の映画の詳細を取得します。
        /// キャッシュにヒットした場合はキャッシュから返します。存在しない場合やエラー時は例外情報を含む Result を返します（例外はスローしません）。
        /// </summary>
        public async Task<Result<MovieDetailDto>> GetMovieByIdAsync(long id)
        {
            try
            {
                // キャッシュから取得を試みる
                var cachedDto = await _cache.GetByIdAsync(id).ConfigureAwait(false);
                if (cachedDto is not null)
                {
                    _logger.LogDebug("映画詳細をキャッシュから取得しました。MovieId={MovieId}", id);
                    return Result.FromValue(cachedDto);
                }

                var entity = await _movieRepository.GetMovieByIdAsync(id).ConfigureAwait(false);
                if (entity == null)
                {
                    var knf = new KeyNotFoundException($"Movie with ID {id} not found.");
                    _logger.LogWarning(knf, "Movie with ID {MovieId} not found.", id);
                    return Result.FromException<MovieDetailDto>(knf);
                }

                var dto = MapToMovieDetailDto(entity);

                // キャッシュに保存する
                await _cache.SetByIdAsync(id, dto).ConfigureAwait(false);

                return Result.FromValue(dto);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving movie with ID {MovieId}.", id);
                return Result.FromException<MovieDetailDto>(ex);
            }
        }

        /// <summary>
        /// 映画詳細ページの初期表示に必要なコア詳細を取得します。
        /// 外部レビュースコアと配信情報は別 API で取得する前提のため含めません。
        /// </summary>
        public async Task<Result<MovieDetailDto>> GetMovieCoreDetailAsync(long id)
        {
            try
            {
                var entity = await _movieRepository.GetMovieCoreByIdAsync(id).ConfigureAwait(false);
                if (entity == null)
                {
                    var knf = new KeyNotFoundException($"Movie with ID {id} not found.");
                    _logger.LogWarning(knf, "Movie with ID {MovieId} not found.", id);
                    return Result.FromException<MovieDetailDto>(knf);
                }

                return Result.FromValue(MapToMovieCoreDetailDto(entity));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving movie core detail with ID {MovieId}.", id);
                return Result.FromException<MovieDetailDto>(ex);
            }
        }

        /// <summary>
        /// 映画に紐づく外部レビュースコアだけを取得します。
        /// </summary>
        public async Task<Result<MovieExternalReviewScoresDto>> GetMovieReviewScoresAsync(long id)
        {
            try
            {
                var reviewScores = await _movieRepository.GetMovieReviewScoresByIdAsync(id).ConfigureAwait(false);
                return Result.FromValue(MapToMovieReviewScoresDto(reviewScores));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving movie review scores with ID {MovieId}.", id);
                return Result.FromException<MovieExternalReviewScoresDto>(ex);
            }
        }

        /// <summary>
        /// 映画に紐づく配信情報だけを取得します。
        /// </summary>
        public async Task<Result<MovieWatchProvidersResponseDto>> GetMovieWatchProvidersAsync(long id)
        {
            try
            {
                var snapshot = await _movieRepository.GetMovieWatchProvidersByIdAsync(id).ConfigureAwait(false);
                return Result.FromValue(MapToMovieWatchProvidersDto(snapshot));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving movie watch providers with ID {MovieId}.", id);
                return Result.FromException<MovieWatchProvidersResponseDto>(ex);
            }
        }

        /// <summary>
        /// タイトル（原題または邦題）で映画を検索します。
        /// 成功時は <see cref="Result{MoviesList}"/> を返します。MoviesList にはページ情報・総件数および MovieSummaryDto のリストが含まれます。
        /// 失敗時は例外情報を含む Result を返します（例外はスローしません）。
        /// </summary>
        public async Task<Result<MoviesList>> SearchMoviesByTitleAsync(string query, int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, Guid? userId = null, bool ownedOnly = false, bool wishlistOnly = false, long? tagId = null)
        {
            try
            {
                var pagedResult = await _movieRepository.SearchMoviesByTitleAsync(query, skip, take, sortBy, sortOrder, userId, ownedOnly, wishlistOnly, tagId).ConfigureAwait(false);
                var dtos = pagedResult.Items.Select(m => MapToMovieSummaryDto(m)).ToList();
                await EnrichWithUserContextAsync(dtos, userId).ConfigureAwait(false);

                var page = take > 0 ? skip / take + 1 : 1;
                var totalPage = take > 0 ? Math.Max(1, (int)Math.Ceiling((double)pagedResult.TotalCount / take)) : 1;

                var moviesList = new MoviesList
                {
                    Page = page,
                    TotalPage = totalPage,
                    TotalResults = pagedResult.TotalCount,
                    Results = dtos,
                };
                return Result.FromValue(moviesList);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while searching movies with query={Query}, sortBy={SortBy}, sortOrder={SortOrder}, userId={UserId}.", query, sortBy, sortOrder, userId);
                return Result.FromException<MoviesList>(ex);
            }
        }

        /// <summary>
        /// 新しい映画を登録します。入力は MovieCreateDto を受け取ります。
        /// 成功時は追加された <see cref="MovieDetailDto"/> を格納した Result を返します。失敗時は例外情報を含む Result を返します。
        /// </summary>
        public Task<Result<MovieDetailDto>> AddMovieAsync(MovieCreateDto dto) => AddMovieAsync(dto, null);

        internal Task<Result<MovieDetailDto>> AddMovieAsync(MovieCreateDto dto, Func<Task>? validate,
            Func<MovieDetailDto, Task>? recordCreation = null, Func<Task<MovieDetailDto?>>? replay = null)
        {
            if (dto.Runtime is < 0)
            {
                return Task.FromResult(Result.FromException<MovieDetailDto>(new ArgumentException("上映時間に負の値は指定できません。", nameof(dto))));
            }

            return SaveMovieAsync(async () =>
            {
                var entity = _mapper.ToEntity(dto);

                // 同一キー {PersonId, Role} を持つ重複クレジットを除去する。
                // TMDB 等の外部データに重複クレジットが含まれる場合、EF Core のトラッキングエラーを防ぐ。
                entity.Credits = entity.Credits
                    .GroupBy(c => (c.PersonId, c.Role))
                    .Select(g => g.First())
                    .ToList();

                var added = await _movieRepository.AddMovieAsync(entity).ConfigureAwait(false);

                await SynchronizeMovieRelationsAsync(
                    added.Id,
                    dto.SeriesIds,
                    dto.TagIds,
                    dto.GenreIds,
                    dto.ProductionCompanyIds).ConfigureAwait(false);

                var refreshed = await _movieRepository.GetMovieByIdAsync(added.Id).ConfigureAwait(false);
                var detail = MapToMovieDetailDto(refreshed);
                if (recordCreation is not null)
                    await recordCreation(detail).ConfigureAwait(false);
                return (detail, []);
            }, validate, enqueueWatchProviderFetch: true, replay: replay);
        }

        /// <summary>
        /// 既存の映画と関連を更新し、更新後の詳細を返します。
        /// </summary>
        public Task<Result<MovieDetailDto>> UpdateMovieAsync(MovieUpdateDto dto) => UpdateMovieAsync(dto, null);

        internal Task<Result<MovieDetailDto>> UpdateMovieAsync(MovieUpdateDto dto, Func<Task>? validate, bool fillMissing = false,
            Func<MovieDetailDto, Task>? recordUpdate = null, Func<Task<MovieDetailDto?>>? replay = null)
        {
            if (dto.Runtime is < 0)
            {
                return Task.FromResult(Result.FromException<MovieDetailDto>(new ArgumentException("上映時間に負の値は指定できません。", nameof(dto))));
            }

            return SaveMovieAsync(async () =>
            {
                var existing = await _movieRepository.GetMovieByIdAsync(dto.Id).ConfigureAwait(false);
                if (existing == null)
                {
                    throw new KeyNotFoundException($"Movie with ID {dto.Id} not found.");
                }

                if (fillMissing)
                    PreserveRegisteredMetadata(dto, existing);

                // ReleasedDate・Runtime が null の場合は既存の値を保持するため、マッピング前に保存しておく
                var originalReleasedDate = existing.ReleasedDate;
                var originalRuntime = existing.Runtime;

                // 更新前の外部IDを退避し、変更・削除されたキーもキャッシュ無効化できるようにする
                var preUpdateExternalIds = existing.ExternalIds?.ToList() ?? [];
                var preUpdateImages = existing.Images?.ToList() ?? [];

                // Mapper による既存エンティティの更新（Id は無視される想定）
                _mapper.UpdateEntity(dto, existing);

                // ReleasedDate が未指定（null）の場合は既存の値に戻す
                if (!dto.ReleasedDate.HasValue)
                {
                    existing.ReleasedDate = originalReleasedDate;
                }

                // Runtime が未指定（null）の場合は既存の値に戻す
                if (!dto.Runtime.HasValue)
                {
                    existing.Runtime = originalRuntime;
                }

                // 関連エンティティは更新グラフから外し、Movies 行（スカラー）だけを更新する。
                // AsNoTracking で読み込んだ既存の多対多/所有エンティティをそのまま Update すると、
                // 既存の関連行（中間テーブルやクレジット等）を再 INSERT しようとして主キー違反になるため。
                // 関連は後続の同期/置換処理でリポジトリ側から個別に反映する。
                existing.Credits = new List<MovieCredit>();
                existing.ExternalIds = new List<ExternalServiceId>();
                existing.Images = new List<Image>();
                existing.Genres = new List<Genre>();
                existing.Series = new List<Series>();
                existing.Tags = new List<Tag>();
                existing.ProductionCompanies = new List<ProductionCompany>();

                var updated = await _movieRepository.UpdateMovieAsync(existing).ConfigureAwait(false);
                await SynchronizeMovieRelationsAsync(
                    updated.Id,
                    dto.SeriesIds,
                    dto.TagIds,
                    dto.GenreIds.Select(id => (int)id),
                    dto.ProductionCompanyIds).ConfigureAwait(false);

                // クレジット・外部ID・画像は、新しいデータが指定された場合のみ置換する（空の場合は既存を保持）。
                if (dto.Credits.Cast.Count > 0 || dto.Credits.Crew.Count > 0)
                {
                    await _movieRepository.SetMovieCreditsAsync(updated.Id, MapCreditsToEntities(dto.Credits)).ConfigureAwait(false);
                }
                if (dto.ExternalIds.Count > 0)
                {
                    var externalIdEntities = dto.ExternalIds
                        .Select(e => new ExternalServiceId { MovieId = updated.Id, Provider = e.Provider, ExternalId = e.ExternalId, Url = e.Url });
                    if (fillMissing)
                    {
                        _db.ExternalIds.AddRange(externalIdEntities);
                        await _db.SaveChangesAsync().ConfigureAwait(false);
                    }
                    else
                    {
                        await _movieRepository.SetMovieExternalIdsAsync(updated.Id, externalIdEntities).ConfigureAwait(false);
                    }
                }
                if (dto.Images.Count > 0)
                {
                    var imageEntities = dto.Images
                        .Select(i => new Image
                        {
                            Path = i.Path,
                            Description = i.Description,
                            // 保存済みの同一画像だけ管理ストレージとの関連を保持する。
                            Source = preUpdateImages.FirstOrDefault(image => image.Path == i.Path)?.Source ?? ImageSource.External,
                        });
                    await _movieRepository.SetMovieImagesAsync(updated.Id, imageEntities).ConfigureAwait(false);
                }

                var refreshed = await _movieRepository.GetMovieByIdAsync(updated.Id).ConfigureAwait(false);
                var detail = MapToMovieDetailDto(refreshed);
                if (recordUpdate is not null)
                    await recordUpdate(detail).ConfigureAwait(false);
                return (detail, preUpdateExternalIds);
            }, validate, replay: replay);
        }

        private static void PreserveRegisteredMetadata(MovieUpdateDto dto, Movie movie)
        {
            if (!string.IsNullOrWhiteSpace(movie.Title)) dto.Title = movie.Title;
            if (!string.IsNullOrWhiteSpace(movie.OriginalTitle)) dto.OriginalTitle = movie.OriginalTitle;
            if (!string.IsNullOrWhiteSpace(movie.Overview)) dto.Overview = movie.Overview;
            if (movie.ReleasedDate != default) dto.ReleasedDate = movie.ReleasedDate;
            if (movie.Runtime.HasValue) dto.Runtime = movie.Runtime;
            if (movie.Countries.Count > 0) dto.Countries = movie.Countries;
            if (movie.Languages.Count > 0) dto.Languages = movie.Languages;
            if (movie.Genres.Count > 0) dto.GenreIds = movie.Genres.Select(item => (long)item.Id).ToList();
            if (movie.Series.Count > 0) dto.SeriesIds = movie.Series.Select(item => item.Id).ToList();
            if (movie.ProductionCompanies.Count > 0) dto.ProductionCompanyIds = movie.ProductionCompanies.Select(item => item.Id).ToList();
            dto.TagIds = movie.Tags.Select(item => item.Id).ToList();
            if (movie.Credits.Count > 0) dto.Credits = new();
            if (movie.Images.Count > 0) dto.Images.Clear();
            dto.ExternalIds.RemoveAll(id => movie.ExternalIds.Any(existing => existing.Provider == id.Provider));
        }

        private async Task<Result<MovieDetailDto>> SaveMovieAsync(
            Func<Task<(MovieDetailDto Movie, IReadOnlyList<ExternalServiceId> PreviousExternalIds)>> save,
            Func<Task>? validate = null,
            bool enqueueWatchProviderFetch = false,
            Func<Task<MovieDetailDto?>>? replay = null)
        {
            MovieDetailDto movie;
            IReadOnlyList<ExternalServiceId> previousExternalIds;

            try
            {
                // 重複検査と更新前の外部 ID の読み取り結果を保存完了まで保護する。
                await using var transaction = await _db.Database.BeginTransactionAsync(IsolationLevel.Serializable).ConfigureAwait(false);
                if (replay is not null && await replay().ConfigureAwait(false) is { } saved)
                    return Result.FromValue(saved);

                if (validate is not null)
                {
                    await validate().ConfigureAwait(false);
                }
                (movie, previousExternalIds) = await save().ConfigureAwait(false);
                await transaction.CommitAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _db.ChangeTracker.Clear();
                _logger.LogError(ex, "映画の保存に失敗しました。");
                return Result.FromException<MovieDetailDto>(ex);
            }

            try
            {
                var externalIds = previousExternalIds.Concat(movie.ExternalIds.Select(item =>
                    new ExternalServiceId { Provider = item.Provider, ExternalId = item.ExternalId }));
                await _cache.InvalidateAsync(movie.Id, externalIds.DistinctBy(item => (item.Provider, item.ExternalId)))
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "映画保存後のキャッシュ無効化に失敗しました。MovieId={MovieId}", movie.Id);
            }

            if (enqueueWatchProviderFetch)
            {
                EnqueueWatchProviderFetch(movie.Id);
            }

            return Result.FromValue(movie);
        }

        /// <summary>
        /// 指定 ID の映画を削除します。成功時は true を返します。
        /// 存在しない場合やエラー時は例外情報を含む Result を返します。
        /// </summary>
        public async Task<Result<bool>> DeleteMovieAsync(long id)
        {
            try
            {
                // 削除前に外部IDリストを取得しておく（削除後はアクセスできないため）
                Movie? existing = null;
                try
                {
                    existing = await _movieRepository.GetMovieByIdAsync(id).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "削除前の映画取得に失敗しました。MovieId={MovieId}", id);
                }

                await _movieRepository.DeleteMovieAsync(id).ConfigureAwait(false);

                // 削除後にキャッシュを無効化する（内部IDおよび外部プロバイダーID）
                await _cache.InvalidateAsync(id, existing?.ExternalIds ?? Enumerable.Empty<ExternalServiceId>()).ConfigureAwait(false);

                return Result.FromValue(true);
            }
            catch (KeyNotFoundException knfEx)
            {
                _logger.LogError(knfEx, "Movie with ID {MovieId} not found for deletion.", id);
                return Result.FromException<bool>(knfEx);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while deleting movie with ID {MovieId}.", id);
                return Result.FromException<bool>(ex);
            }
        }

        /// <summary>
        /// 外部プロバイダーIDを使用して映画詳細を取得します。
        /// キャッシュにヒットした場合はキャッシュから返します。
        /// 映画が見つからない場合は KeyNotFoundException を含む Result を返します。
        /// </summary>
        /// <param name="provider">外部プロバイダー（例：Tmdb, Imdb）</param>
        /// <param name="externalId">外部サービス側のID</param>
        public async Task<Result<MovieDetailDto>> GetMovieByExternalIdAsync(ExternalProvider provider, string externalId)
        {
            try
            {
                // キャッシュから取得を試みる
                var cachedDto = await _cache.GetByExternalIdAsync(provider, externalId).ConfigureAwait(false);
                if (cachedDto is not null)
                {
                    _logger.LogDebug("映画詳細をキャッシュから取得しました。Provider={Provider}, ExternalId={ExternalId}", provider, externalId);
                    return Result.FromValue(cachedDto);
                }

                var movie = await _movieRepository.GetMovieByExternalIdAsync(provider, externalId).ConfigureAwait(false);
                var movieDto = MapToMovieDetailDto(movie);

                // キャッシュに保存する
                await _cache.SetByExternalIdAsync(provider, externalId, movieDto).ConfigureAwait(false);

                return Result.FromValue(movieDto);
            }
            catch (InvalidOperationException ioEx)
            {
                var knf = new KeyNotFoundException($"Movie not found with provider={provider} and externalId={externalId}", ioEx);
                _logger.LogError(knf, "Movie not found with provider={Provider} and externalId={ExternalId}.", provider, externalId);
                return Result.FromException<MovieDetailDto>(knf);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving movie with provider={Provider} and externalId={ExternalId}.", provider, externalId);
                return Result.FromException<MovieDetailDto>(ex);
            }
        }

        #region private
        /// <summary>
        /// 登録された映画の配信情報の取得をキューへ依頼します。
        /// 取り込みが無効なら投入しません。投入の失敗は登録の失敗にしません。
        /// </summary>
        private void EnqueueWatchProviderFetch(long movieId)
        {
            try
            {
                if (!_watchProviderOptions.Value.RegistrationEnabled)
                {
                    return;
                }

                _watchProviderQueue.TryEnqueue(movieId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "配信情報の取得依頼に失敗しました。movieId={MovieId}", movieId);
            }
        }

        /// <summary>
        /// 映画エンティティを詳細 DTO に変換し、外部サービスのレビュースコアと配信情報を付与します。
        /// </summary>
        private MovieDetailDto MapToMovieDetailDto(Movie movie)
        {
            var dto = MapToMovieCoreDetailDto(movie);
            var reviewScores = MapToMovieReviewScoresDto(movie.ExternalReviewScores);
            dto.TmdbReviewScore = reviewScores.TmdbReviewScore;
            dto.TmdbVoteCount = reviewScores.TmdbVoteCount;
            dto.ImdbReviewScore = reviewScores.ImdbReviewScore;
            dto.ImdbVoteCount = reviewScores.ImdbVoteCount;
            var watchProviders = MapToMovieWatchProvidersDto(new MovieWatchProviderSnapshot
            {
                WatchProviders = movie.WatchProviders,
                WatchProviderState = movie.WatchProviderState,
            });
            dto.WatchProviders = watchProviders.WatchProviders;
            dto.WatchPageUrl = watchProviders.WatchPageUrl;
            return dto;
        }

        private MovieDetailDto MapToMovieCoreDetailDto(Movie movie)
        {
            return _mapper.ToDetailDto(movie);
        }

        private static MovieExternalReviewScoresDto MapToMovieReviewScoresDto(IReadOnlyList<MovieReviewScore> reviewScores)
        {
            var movie = new Movie
            {
                ExternalReviewScores = reviewScores.ToList(),
            };
            var (tmdbScore, tmdbVoteCount) = MovieReviewScoreResolver.Resolve(movie, ExternalProvider.Tmdb);
            var (imdbScore, imdbVoteCount) = MovieReviewScoreResolver.Resolve(movie, ExternalProvider.Imdb);
            return new MovieExternalReviewScoresDto
            {
                TmdbReviewScore = tmdbScore,
                TmdbVoteCount = tmdbVoteCount,
                ImdbReviewScore = imdbScore,
                ImdbVoteCount = imdbVoteCount,
            };
        }

        private MovieWatchProvidersResponseDto MapToMovieWatchProvidersDto(MovieWatchProviderSnapshot snapshot)
        {
            var movie = new Movie
            {
                WatchProviders = snapshot.WatchProviders.ToList(),
                WatchProviderState = snapshot.WatchProviderState,
            };
            var (watchProviders, watchPageUrl) = _watchProviderResolver.Resolve(movie);
            return new MovieWatchProvidersResponseDto
            {
                WatchProviders = watchProviders,
                WatchPageUrl = watchPageUrl,
            };
        }

        private MovieSummaryDto MapToMovieSummaryDto(Movie movie)
        {
            var dto = _mapper.ToSummaryDto(movie);
            // Description が "Poster"（大文字小文字を無視）の先頭画像を優先し、なければ映画に紐づく先頭画像を使う
            var posterImage = movie.Images.FirstOrDefault(i => string.Equals(i.Description, "Poster", StringComparison.OrdinalIgnoreCase))
                ?? movie.Images.FirstOrDefault();
            dto.MainImageUrl = posterImage?.Path;
            // 一覧では投票数と IMDb スコアを使わないため、TMDB のスコアのみ設定する
            var (tmdbScore, _) = MovieReviewScoreResolver.Resolve(movie, ExternalProvider.Tmdb);
            dto.TmdbReviewScore = tmdbScore;
            return dto;
        }

        /// <summary>
        /// 映画サマリー一覧にユーザー固有情報（所有状態・レビュースコア）を付与します。
        /// userId が null の場合や一覧が空の場合は何もしません。
        /// </summary>
        private async Task EnrichWithUserContextAsync(List<MovieSummaryDto> dtos, Guid? userId)
        {
            if (userId is null || dtos.Count == 0)
            {
                return;
            }

            var movieIds = dtos.Select(d => d.Id).ToList();
            var ownedMovieIds = await _ownershipRepository.GetOwnedMovieIdsAsync(userId.Value, movieIds).ConfigureAwait(false);
            var reviewScores = await _reviewRepository.GetByMovieIdsAsync(userId.Value, movieIds).ConfigureAwait(false);

            foreach (var dto in dtos)
            {
                dto.Owned = ownedMovieIds.Contains(dto.Id);
                dto.ReviewScore = reviewScores.TryGetValue(dto.Id, out var score) ? score : null;
            }
        }
        #endregion

        /// <summary>
        /// 複数の外部IDに対応する映画の内部IDを単一クエリで一括取得します。
        /// 戻り値は「外部ID → 映画内部ID」のマッピングです。見つからなかった外部IDはマッピングに含まれません。
        /// </summary>
        public async Task<Result<Dictionary<string, long>>> GetMovieIdsByExternalIdsAsync(ExternalProvider provider, IEnumerable<string> externalIds)
        {
            try
            {
                var mapping = await _movieRepository.GetMovieIdsByExternalIdsAsync(provider, externalIds).ConfigureAwait(false);
                return Result.FromValue(mapping);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "外部ID一括取得中にエラーが発生しました。Provider={Provider}", provider);
                return Result.FromException<Dictionary<string, long>>(ex);
            }
        }

        /// <summary>
        /// 映画の基本情報（邦題・原題・公開日・上映時間・製作国・言語・ジャンル・シリーズ・説明）のみを更新します。
        /// クレジット・外部ID・画像には影響しません。TagIds が null の場合は既存のタグ関連を保持します。
        /// ReleasedDate が null の場合は既存値を保持します。SeriesIds が null の場合は既存のシリーズ関連を保持します。
        /// </summary>
        public Task<Result<MovieDetailDto>> UpdateMovieBasicInfoAsync(long id, MovieBasicInfoUpdateDto dto)
        {
            if (string.IsNullOrWhiteSpace(dto.Title))
            {
                return Task.FromResult(Result.FromException<MovieDetailDto>(new ArgumentException("タイトルは必須です。", nameof(dto))));
            }

            if (dto.Runtime is < 0)
            {
                return Task.FromResult(Result.FromException<MovieDetailDto>(new ArgumentException("上映時間に負の値は指定できません。", nameof(dto))));
            }

            return SaveMovieAsync(async () =>
            {
                var existing = await GetMovieOrNullAsync(id).ConfigureAwait(false);
                if (existing == null)
                {
                    throw new KeyNotFoundException($"Movie with ID {id} not found.");
                }

                // タグは保存前に検証する（存在しない ID・種別不一致は 400 として扱う）
                List<long>? normalizedTagIds = null;
                if (dto.TagIds is not null)
                {
                    var (tagError, normalized) = await TagIdsValidator.ValidateAsync(_tagRepository, dto.TagIds, TagKind.Movie).ConfigureAwait(false);
                    if (tagError is not null)
                    {
                        throw tagError;
                    }
                    normalizedTagIds = normalized;
                }

                existing.Title = dto.Title;
                existing.OriginalTitle = dto.OriginalTitle;
                existing.Runtime = dto.Runtime;
                existing.Overview = dto.Overview;
                existing.Countries = dto.Countries.ToList();
                existing.Languages = dto.Languages.ToList();

                // ReleasedDate が未指定（null）の場合は既存値を保持する
                if (dto.ReleasedDate.HasValue)
                {
                    existing.ReleasedDate = dto.ReleasedDate.Value;
                }

                // 基本情報のみの更新のため、関連エンティティは更新グラフから外して Movies 行だけを更新する。
                // AsNoTracking で読み込んだ同一人物（複数クレジット兼任）の重複インスタンスを
                // Update でアタッチするとトラッキング競合になるため、その防止も兼ねる。
                existing.Credits = new List<MovieCredit>();
                existing.ExternalIds = new List<ExternalServiceId>();
                existing.Images = new List<Image>();
                existing.Genres = new List<Genre>();
                existing.Series = new List<Series>();
                existing.Tags = new List<Tag>();
                existing.ProductionCompanies = new List<ProductionCompany>();

                await _movieRepository.UpdateMovieAsync(existing).ConfigureAwait(false);

                // ジャンルの関連を同期する（タグ・制作会社には触れない）
                await _movieRepository.SetMovieGenresAsync(id, dto.GenreIds.Select(g => (int)g)).ConfigureAwait(false);

                // シリーズは指定された場合のみ同期する（null は既存維持）
                if (dto.SeriesIds is not null)
                {
                    await _movieRepository.SetMovieSeriesAsync(id, dto.SeriesIds).ConfigureAwait(false);
                }

                // タグは指定された場合のみ同期する（null は既存維持、空配列は全解除）
                if (normalizedTagIds is not null)
                {
                    await _movieRepository.SetMovieTagsAsync(id, normalizedTagIds).ConfigureAwait(false);
                }

                var refreshed = await _movieRepository.GetMovieByIdAsync(id).ConfigureAwait(false);
                return (MapToMovieDetailDto(refreshed), []);
            });
        }

        /// <summary>
        /// 映画にクレジットを1件追加します。
        /// 人物が存在しない場合・Role=Cast で役名が空白の場合はバリデーション失敗、
        /// 同一（PersonId, Role）のクレジットが既に存在する場合は競合の Result を返します。
        /// </summary>
        public async Task<Result<MovieDetailDto>> AddCreditAsync(long movieId, MovieCreditInputDto dto)
        {
            try
            {
                if (dto.Role == CreditRole.Cast && string.IsNullOrWhiteSpace(dto.CharacterName))
                {
                    return Result.FromException<MovieDetailDto>(new ArgumentException("キャストには役名が必須です。", nameof(dto)));
                }

                var existing = await GetMovieOrNullAsync(movieId).ConfigureAwait(false);
                if (existing == null)
                {
                    return Result.FromException<MovieDetailDto>(new KeyNotFoundException($"Movie with ID {movieId} not found."));
                }

                var personExists = await _movieRepository.PersonExistsAsync(dto.PersonId).ConfigureAwait(false);
                if (!personExists)
                {
                    return Result.FromException<MovieDetailDto>(new ArgumentException($"指定された人物 (Id={dto.PersonId}) は存在しません。", nameof(dto)));
                }

                if (existing.Credits.Any(c => c.PersonId == dto.PersonId && c.Role == dto.Role))
                {
                    return Result.FromException<MovieDetailDto>(new ConflictException($"同一の人物 (Id={dto.PersonId}) とロール ({dto.Role}) のクレジットが既に存在します。"));
                }

                var credit = new MovieCredit
                {
                    MovieId = movieId,
                    PersonId = dto.PersonId,
                    Role = dto.Role,
                    CharacterName = dto.Role == CreditRole.Cast ? dto.CharacterName : string.Empty,
                };
                await _movieRepository.AddCreditAsync(credit).ConfigureAwait(false);

                var refreshed = await _movieRepository.GetMovieByIdAsync(movieId).ConfigureAwait(false);
                await _cache.InvalidateAsync(movieId, refreshed.ExternalIds ?? []).ConfigureAwait(false);

                return Result.FromValue(MapToMovieDetailDto(refreshed));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "クレジット追加中にエラーが発生しました。MovieId={MovieId}, PersonId={PersonId}, Role={Role}", movieId, dto.PersonId, dto.Role);
                return Result.FromException<MovieDetailDto>(ex);
            }
        }

        /// <summary>
        /// 複合キー（MovieId, PersonId, Role）で特定したクレジットを削除します。
        /// 映画またはクレジットが存在しない場合は KeyNotFoundException を含む Result を返します。
        /// </summary>
        public async Task<Result<bool>> RemoveCreditAsync(long movieId, long personId, CreditRole role)
        {
            try
            {
                var existing = await GetMovieOrNullAsync(movieId).ConfigureAwait(false);
                if (existing == null)
                {
                    return Result.FromException<bool>(new KeyNotFoundException($"Movie with ID {movieId} not found."));
                }

                var removed = await _movieRepository.RemoveCreditAsync(movieId, personId, role).ConfigureAwait(false);
                if (!removed)
                {
                    return Result.FromException<bool>(new KeyNotFoundException($"Credit (MovieId={movieId}, PersonId={personId}, Role={role}) not found."));
                }

                await _cache.InvalidateAsync(movieId, existing.ExternalIds ?? []).ConfigureAwait(false);
                return Result.FromValue(true);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "クレジット削除中にエラーが発生しました。MovieId={MovieId}, PersonId={PersonId}, Role={Role}", movieId, personId, role);
                return Result.FromException<bool>(ex);
            }
        }

        /// <summary>
        /// 映画に外部サービスIDを1件追加します。URL はプロバイダーと外部IDからバックエンドで生成します。
        /// 同一プロバイダーの外部IDが既に登録済みの場合は競合の Result を返します。
        /// </summary>
        public async Task<Result<MovieDetailDto>> AddExternalIdAsync(long movieId, ExternalServiceIdRegisterDTO dto)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dto.ExternalId))
                {
                    return Result.FromException<MovieDetailDto>(new ArgumentException("外部IDは必須です。", nameof(dto)));
                }

                var existing = await GetMovieOrNullAsync(movieId).ConfigureAwait(false);
                if (existing == null)
                {
                    return Result.FromException<MovieDetailDto>(new KeyNotFoundException($"Movie with ID {movieId} not found."));
                }

                if (existing.ExternalIds.Any(e => e.Provider == dto.Provider))
                {
                    return Result.FromException<MovieDetailDto>(new ConflictException($"プロバイダー {dto.Provider} の外部IDは既に登録されています。"));
                }

                var externalServiceId = new ExternalServiceId
                {
                    MovieId = movieId,
                    Provider = dto.Provider,
                    ExternalId = dto.ExternalId.Trim(),
                    Url = BuildExternalUrl(dto.Provider, dto.ExternalId.Trim()),
                };
                await _movieRepository.AddExternalIdAsync(externalServiceId).ConfigureAwait(false);

                var refreshed = await _movieRepository.GetMovieByIdAsync(movieId).ConfigureAwait(false);
                await _cache.InvalidateAsync(movieId, refreshed.ExternalIds ?? []).ConfigureAwait(false);

                return Result.FromValue(MapToMovieDetailDto(refreshed));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "外部ID追加中にエラーが発生しました。MovieId={MovieId}, Provider={Provider}", movieId, dto.Provider);
                return Result.FromException<MovieDetailDto>(ex);
            }
        }

        /// <summary>
        /// 指定した映画に紐付く外部サービスIDを削除します。
        /// 映画が存在しない場合・外部IDが当該映画に紐付かない場合は KeyNotFoundException を含む Result を返します。
        /// </summary>
        public async Task<Result<bool>> RemoveExternalIdAsync(long movieId, long externalServiceIdId)
        {
            try
            {
                var existing = await GetMovieOrNullAsync(movieId).ConfigureAwait(false);
                if (existing == null)
                {
                    return Result.FromException<bool>(new KeyNotFoundException($"Movie with ID {movieId} not found."));
                }

                if (existing.ExternalIds.All(e => e.Id != externalServiceIdId))
                {
                    return Result.FromException<bool>(new KeyNotFoundException($"External id (Id={externalServiceIdId}) is not linked to movie (Id={movieId})."));
                }

                var removed = await _movieRepository.RemoveExternalIdAsync(movieId, externalServiceIdId).ConfigureAwait(false);
                if (!removed)
                {
                    return Result.FromException<bool>(new KeyNotFoundException($"External id (Id={externalServiceIdId}) not found."));
                }

                // 削除した外部IDも含めてキャッシュを無効化する
                await _cache.InvalidateAsync(movieId, existing.ExternalIds ?? []).ConfigureAwait(false);
                return Result.FromValue(true);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "外部ID削除中にエラーが発生しました。MovieId={MovieId}, ExternalServiceIdId={ExternalServiceIdId}", movieId, externalServiceIdId);
                return Result.FromException<bool>(ex);
            }
        }

        #region private (movie edit)

        /// <summary>
        /// 指定 ID の映画を取得します。存在しない場合は null を返します（リポジトリの例外も null に変換します）。
        /// </summary>
        private async Task<Movie?> GetMovieOrNullAsync(long id)
        {
            try
            {
                return await _movieRepository.GetMovieByIdAsync(id).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // リポジトリ実装は映画が存在しない場合に InvalidOperationException を投げる
                return null;
            }
        }

        /// <summary>
        /// プロバイダーと外部IDから参照 URL を生成します。生成ルールが未定義のプロバイダーは null を返します。
        /// </summary>
        private static string? BuildExternalUrl(ExternalProvider provider, string externalId)
        {
            var encodedId = Uri.EscapeDataString(externalId);
            return provider switch
            {
                ExternalProvider.Tmdb => $"https://www.themoviedb.org/movie/{encodedId}",
                ExternalProvider.Imdb => $"https://www.imdb.com/title/{encodedId}/",
                ExternalProvider.UNext => $"https://video.unext.jp/title/{encodedId}",
                ExternalProvider.Letterboxd => $"https://letterboxd.com/film/{encodedId}/",
                ExternalProvider.Wikidata => $"https://www.wikidata.org/wiki/{encodedId}",
                ExternalProvider.Allcinema => $"https://www.allcinema.net/cinema/{encodedId}",
                ExternalProvider.AllMovie => $"https://www.allmovie.com/movie/-{encodedId}",
                // Wikipedia / Rotten Tomatoes / Metacritic は ID から URL を一意に決められないため、
                // Wikidata からの取り込み時に保存された Url を使用する
                _ => null,
            };
        }

        #endregion
    }
}
