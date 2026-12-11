using DotNext;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// ユーザーの人物レビュー（評価）サービスのインターフェース。
    /// </summary>
    public interface IUserPersonReviewService
    {
        /// <summary>
        /// 指定ユーザーの指定人物のレビューを取得します。存在しない場合は null を返します。
        /// </summary>
        Task<Result<UserPersonReviewDto?>> GetAsync(Guid userId, long personId);

        /// <summary>
        /// 指定ユーザーの複数人物のレビューを一括取得します。人物IDをキー、評価点数を値とする辞書を返します。
        /// </summary>
        Task<Result<Dictionary<long, int>>> GetByPersonIdsAsync(Guid userId, IEnumerable<long> personIds);

        /// <summary>
        /// レビューを追加または更新します（Upsert）。
        /// </summary>
        Task<Result<UserPersonReviewDto>> UpsertAsync(Guid userId, long personId, int rating, string? internalNote);

        /// <summary>
        /// レビューを削除します。
        /// </summary>
        Task<Result<bool>> DeleteAsync(Guid userId, long personId);
    }
}
