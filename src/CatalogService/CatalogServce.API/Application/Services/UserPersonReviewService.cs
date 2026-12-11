using DotNext;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// ユーザーの人物レビュー（評価）に関するビジネスロジックを提供するサービスクラス。
    /// </summary>
    public class UserPersonReviewService : IUserPersonReviewService
    {
        private readonly ILogger<UserPersonReviewService> _logger;
        private readonly IUserPersonReviewRepository _repository;
        private readonly UserPersonReviewMapper _mapper;

        public UserPersonReviewService(ILogger<UserPersonReviewService> logger, IUserPersonReviewRepository repository, UserPersonReviewMapper mapper)
        {
            _logger = logger;
            _repository = repository;
            _mapper = mapper;
        }

        /// <summary>
        /// 指定ユーザーの指定人物のレビューを取得します。存在しない場合は null を返します。
        /// </summary>
        public async Task<Result<UserPersonReviewDto?>> GetAsync(Guid userId, long personId)
        {
            try
            {
                var entity = await _repository.GetAsync(userId, personId).ConfigureAwait(false);
                if (entity == null)
                {
                    return Result.FromValue<UserPersonReviewDto?>(null);
                }

                return Result.FromValue<UserPersonReviewDto?>(_mapper.ToDTO(entity));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "人物レビューの取得中にエラーが発生しました。UserId={UserId}, PersonId={PersonId}", userId, personId);
                return Result.FromException<UserPersonReviewDto?>(ex);
            }
        }

        /// <summary>
        /// 指定ユーザーの複数人物のレビューを一括取得します。人物IDをキー、評価点数を値とする辞書を返します。
        /// </summary>
        public async Task<Result<Dictionary<long, int>>> GetByPersonIdsAsync(Guid userId, IEnumerable<long> personIds)
        {
            try
            {
                var result = await _repository.GetByPersonIdsAsync(userId, personIds).ConfigureAwait(false);
                return Result.FromValue(result);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "人物レビューの一括取得中にエラーが発生しました。UserId={UserId}", userId);
                return Result.FromException<Dictionary<long, int>>(ex);
            }
        }

        /// <summary>
        /// レビューを追加または更新します（Upsert）。
        /// </summary>
        public async Task<Result<UserPersonReviewDto>> UpsertAsync(Guid userId, long personId, int rating, string? internalNote)
        {
            if (rating < 1 || rating > 10)
            {
                return Result.FromException<UserPersonReviewDto>(
                    new ArgumentOutOfRangeException(nameof(rating), "評価点数は1〜10の整数で入力してください。"));
            }

            if (internalNote != null && internalNote.Length > 5000)
            {
                return Result.FromException<UserPersonReviewDto>(
                    new ArgumentOutOfRangeException(nameof(internalNote), "メモは5000文字以内で入力してください。"));
            }

            try
            {
                var entity = new UserPersonReview
                {
                    UserId = userId,
                    PersonId = personId,
                    Rating = rating,
                    InternalNote = internalNote,
                };

                var saved = await _repository.UpsertAsync(entity).ConfigureAwait(false);
                return Result.FromValue(_mapper.ToDTO(saved));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "人物レビューの保存中にエラーが発生しました。UserId={UserId}, PersonId={PersonId}", userId, personId);
                return Result.FromException<UserPersonReviewDto>(ex);
            }
        }

        /// <summary>
        /// レビューを削除します。
        /// </summary>
        public async Task<Result<bool>> DeleteAsync(Guid userId, long personId)
        {
            try
            {
                await _repository.DeleteAsync(userId, personId).ConfigureAwait(false);
                return Result.FromValue(true);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "人物レビューの削除中にエラーが発生しました。UserId={UserId}, PersonId={PersonId}", userId, personId);
                return Result.FromException<bool>(ex);
            }
        }
    }
}
