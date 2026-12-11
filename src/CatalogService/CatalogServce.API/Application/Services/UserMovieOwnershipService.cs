using DotNext;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// ユーザーの映画所有情報に関するビジネスロジックを提供するサービスクラス。
    /// </summary>
    public partial class UserMovieOwnershipService : IUserMovieOwnershipService
    {
        private readonly ILogger<UserMovieOwnershipService> _logger;
        private readonly IUserMovieOwnershipRepository _repository;
        private readonly IMovieService _movieService;
        private readonly UserMovieOwnershipMapper _mapper;
        private readonly IMovieRepository _movieRepository;

        /// <summary>所有情報と映画情報の取得・保存に必要な依存関係を受け取ります。</summary>
        public UserMovieOwnershipService(ILogger<UserMovieOwnershipService> logger, IUserMovieOwnershipRepository repository, IMovieService movieService, UserMovieOwnershipMapper mapper, IMovieRepository movieRepository)
        {
            _logger = logger;
            _repository = repository;
            _movieService = movieService;
            _mapper = mapper;
            _movieRepository = movieRepository;
        }

        /// <summary>
        /// 指定ユーザーの指定映画の所有情報を取得します。存在しない場合は null を返します。
        /// </summary>
        public async Task<Result<UserMovieOwnershipDto?>> GetAsync(Guid userId, long movieId)
        {
            try
            {
                var entity = await _repository.GetAsync(userId, movieId).ConfigureAwait(false);
                if (entity == null)
                {
                    return Result.FromValue<UserMovieOwnershipDto?>(null);
                }

                return Result.FromValue<UserMovieOwnershipDto?>(_mapper.ToDTO(entity));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "映画所有情報の取得中にエラーが発生しました。UserId={UserId}, MovieId={MovieId}", userId, movieId);
                return Result.FromException<UserMovieOwnershipDto?>(ex);
            }
        }

        /// <summary>
        /// 所有情報を追加または更新します（Upsert）。
        /// </summary>
        public async Task<Result<UserMovieOwnershipDto>> UpsertAsync(Guid userId, long movieId, string? memo)
        {
            try
            {
                var entity = new UserMovieOwnership
                {
                    UserId = userId,
                    MovieId = movieId,
                    Memo = memo,
                };

                var saved = await _repository.UpsertAsync(entity).ConfigureAwait(false);
                return Result.FromValue(_mapper.ToDTO(saved));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "映画所有情報の保存中にエラーが発生しました。UserId={UserId}, MovieId={MovieId}", userId, movieId);
                return Result.FromException<UserMovieOwnershipDto>(ex);
            }
        }

        /// <summary>
        /// 所有情報を削除します。
        /// </summary>
        public async Task<Result<bool>> DeleteAsync(Guid userId, long movieId)
        {
            try
            {
                await _repository.DeleteAsync(userId, movieId).ConfigureAwait(false);
                return Result.FromValue(true);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "映画所有情報の削除中にエラーが発生しました。UserId={UserId}, MovieId={MovieId}", userId, movieId);
                return Result.FromException<bool>(ex);
            }
        }
        
        /// <summary>
        /// 指定した映画 ID とメモのリストに対して所有情報を一括で追加または更新します。
        /// 存在しない映画 ID は結果の NotFound リストに含まれます。
        /// </summary>
        public async Task<Result<BulkUpsertMovieOwnershipResultDto>> BulkUpsertAsync(Guid userId, IEnumerable<BulkMovieOwnershipItem> items)
        {
            try
            {
                var ownerships = items.Select(item => new UserMovieOwnership
                {
                    UserId = userId,
                    MovieId = item.MovieId,
                    Memo = item.Memo,
                });

                var (saved, notFoundIds) = await _repository.BulkUpsertAsync(userId, ownerships).ConfigureAwait(false);

                var result = new BulkUpsertMovieOwnershipResultDto
                {
                    Succeeded = saved.Select(ToDto).ToList(),
                    NotFound = notFoundIds.Select(id => id.ToString()).ToList(),
                };

                return Result.FromValue(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "映画所有情報の一括登録中にエラーが発生しました。UserId={UserId}", userId);
                return Result.FromException<BulkUpsertMovieOwnershipResultDto>(ex);
            }
        }

        /// <summary>
        /// TMDB ID とメモのリストを受け取り、TMDB ID を MovieCollector 内部 ID に解決した上で
        /// 所有情報を一括で追加または更新します。
        /// MovieCollector に登録されていない TMDB ID は結果の NotFound リストに含まれます。
        /// </summary>
        public async Task<Result<BulkUpsertMovieOwnershipResultDto>> BulkUpsertByTmdbIdAsync(Guid userId, IEnumerable<BulkTmdbOwnershipItem> items)
        {
            try
            {
                var itemList = items.ToList();

                // 重複を除去して単一クエリで TMDB ID → 内部映画 ID を一括解決する
                var tmdbIds = itemList.Select(i => i.TmdbId).Distinct().ToList();
                var lookupResult = await _movieService.GetMovieIdsByExternalIdsAsync(ExternalProvider.Tmdb, tmdbIds).ConfigureAwait(false);
                if (!lookupResult.IsSuccessful)
                {
                    _logger.LogError(lookupResult.Error, "TMDB ID の一括映画情報取得中にエラーが発生しました。");
                    return Result.FromException<BulkUpsertMovieOwnershipResultDto>(lookupResult.Error);
                }

                var tmdbIdToMovieId = lookupResult.Value;
                var notFoundTmdbIds = new List<string>();
                var resolvedItems = new List<BulkMovieOwnershipItem>();

                foreach (var item in itemList)
                {
                    if (tmdbIdToMovieId.TryGetValue(item.TmdbId, out var movieId))
                    {
                        resolvedItems.Add(new BulkMovieOwnershipItem
                        {
                            MovieId = movieId,
                            Memo = item.Memo,
                        });
                    }
                    else
                    {
                        notFoundTmdbIds.Add(item.TmdbId);
                    }
                }

                var bulkResult = new BulkUpsertMovieOwnershipResultDto
                {
                    NotFound = notFoundTmdbIds,
                };

                if (resolvedItems.Count > 0)
                {
                    var upsertResult = await BulkUpsertAsync(userId, resolvedItems).ConfigureAwait(false);
                    if (!upsertResult.IsSuccessful)
                    {
                        return upsertResult;
                    }

                    bulkResult.Succeeded = upsertResult.Value.Succeeded;
                    bulkResult.NotFound.AddRange(upsertResult.Value.NotFound);
                }

                return Result.FromValue(bulkResult);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "TMDB ID による映画所有情報の一括登録中にエラーが発生しました。UserId={UserId}", userId);
                return Result.FromException<BulkUpsertMovieOwnershipResultDto>(ex);
            }
        }

        private static UserMovieOwnershipDto ToDto(UserMovieOwnership entity)
        {
            return new UserMovieOwnershipDto
            {
                UserId = entity.UserId,
                MovieId = entity.MovieId,
                Memo = entity.Memo,
            };
        }

    }
}
