using DotNext;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// ユーザーのほしい映画（Wishlist）に関するビジネスロジックを提供するサービスクラス。
    /// </summary>
    public class UserMovieWishlistService : IUserMovieWishlistService
    {
        private readonly ILogger<UserMovieWishlistService> _logger;
        private readonly IUserMovieWishlistRepository _repository;
        private readonly UserMovieWishlistMapper _mapper;

        public UserMovieWishlistService(ILogger<UserMovieWishlistService> logger, IUserMovieWishlistRepository repository, UserMovieWishlistMapper mapper)
        {
            _logger = logger;
            _repository = repository;
            _mapper = mapper;
        }

        /// <summary>
        /// 指定ユーザーの指定映画の Wishlist 登録を取得します。未登録の場合は null を返します。
        /// </summary>
        public async Task<Result<UserMovieWishlistDto?>> GetAsync(Guid userId, long movieId)
        {
            try
            {
                var entity = await _repository.GetAsync(userId, movieId).ConfigureAwait(false);
                if (entity == null)
                {
                    return Result.FromValue<UserMovieWishlistDto?>(null);
                }

                return Result.FromValue<UserMovieWishlistDto?>(_mapper.ToDTO(entity));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Wishlist 登録の取得中にエラーが発生しました。UserId={UserId}, MovieId={MovieId}", userId, movieId);
                return Result.FromException<UserMovieWishlistDto?>(ex);
            }
        }

        /// <summary>
        /// Wishlist へ登録します（Upsert・冪等）。
        /// 映画がカタログに存在しない場合は KeyNotFoundException を含む Result を返します。
        /// </summary>
        public async Task<Result<UserMovieWishlistDto>> UpsertAsync(Guid userId, long movieId)
        {
            try
            {
                // FK 制約違反を防ぐため、登録前にカタログ存在を確認する
                var movieExists = await _repository.MovieExistsAsync(movieId).ConfigureAwait(false);
                if (!movieExists)
                {
                    return Result.FromException<UserMovieWishlistDto>(
                        new KeyNotFoundException($"指定された映画 (Id={movieId}) は存在しません。"));
                }

                var saved = await _repository.UpsertAsync(userId, movieId).ConfigureAwait(false);
                return Result.FromValue(_mapper.ToDTO(saved));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Wishlist 登録の保存中にエラーが発生しました。UserId={UserId}, MovieId={MovieId}", userId, movieId);
                return Result.FromException<UserMovieWishlistDto>(ex);
            }
        }

        /// <summary>
        /// Wishlist 登録を解除します（冪等）。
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
                _logger.LogError(ex, "Wishlist 登録の削除中にエラーが発生しました。UserId={UserId}, MovieId={MovieId}", userId, movieId);
                return Result.FromException<bool>(ex);
            }
        }
    }
}
