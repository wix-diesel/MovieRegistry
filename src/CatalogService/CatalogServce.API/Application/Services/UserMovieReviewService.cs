using DotNext;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// ユーザーの映画レビュー（評価）に関するビジネスロジックを提供するサービスクラス。
    /// </summary>
    public class UserMovieReviewService : IUserMovieReviewService
    {
        private readonly ILogger<UserMovieReviewService> _logger;
        private readonly IUserMovieReviewRepository _repository;
        private readonly UserMovieReviewMapper _mapper;

        public UserMovieReviewService(ILogger<UserMovieReviewService> logger, IUserMovieReviewRepository repository, UserMovieReviewMapper mapper)
        {
            _logger = logger;
            _repository = repository;
            _mapper = mapper;
        }

        /// <summary>
        /// 指定ユーザーの指定映画のレビューを取得します。存在しない場合は null を返します。
        /// </summary>
        public async Task<Result<UserMovieReviewDto?>> GetAsync(Guid userId, long movieId)
        {
            try
            {
                var entity = await _repository.GetAsync(userId, movieId).ConfigureAwait(false);
                if (entity == null)
                {
                    return Result.FromValue<UserMovieReviewDto?>(null);
                }

                return Result.FromValue<UserMovieReviewDto?>(_mapper.ToDTO(entity));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "映画レビューの取得中にエラーが発生しました。UserId={UserId}, MovieId={MovieId}", userId, movieId);
                return Result.FromException<UserMovieReviewDto?>(ex);
            }
        }

        /// <summary>
        /// 指定ユーザーの複数映画のレビューを一括取得します。映画IDをキー、評価点数を値とする辞書を返します。
        /// </summary>
        public async Task<Result<Dictionary<long, int>>> GetByMovieIdsAsync(Guid userId, IEnumerable<long> movieIds)
        {
            try
            {
                var result = await _repository.GetByMovieIdsAsync(userId, movieIds).ConfigureAwait(false);
                return Result.FromValue(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "映画レビューの一括取得中にエラーが発生しました。UserId={UserId}", userId);
                return Result.FromException<Dictionary<long, int>>(ex);
            }
        }

        /// <summary>
        /// レビューを追加または更新します（Upsert）。
        /// </summary>
        public async Task<Result<UserMovieReviewDto>> UpsertAsync(Guid userId, long movieId, int rating)
        {
            if (rating < 1 || rating > 10)
            {
                return Result.FromException<UserMovieReviewDto>(
                    new ArgumentOutOfRangeException(nameof(rating), "評価点数は1〜10の整数で入力してください。"));
            }

            try
            {
                var entity = new UserMovieReview
                {
                    UserId = userId,
                    MovieId = movieId,
                    Rating = rating,
                };

                var saved = await _repository.UpsertAsync(entity).ConfigureAwait(false);
                return Result.FromValue(_mapper.ToDTO(saved));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "映画レビューの保存中にエラーが発生しました。UserId={UserId}, MovieId={MovieId}", userId, movieId);
                return Result.FromException<UserMovieReviewDto>(ex);
            }
        }

        /// <summary>
        /// レビューを削除します。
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
                _logger.LogError(ex, "映画レビューの削除中にエラーが発生しました。UserId={UserId}, MovieId={MovieId}", userId, movieId);
                return Result.FromException<bool>(ex);
            }
        }
    }
}
