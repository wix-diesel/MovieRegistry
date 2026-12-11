using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// ユーザーの人物レビュー（評価）リポジトリのインターフェース。
    /// </summary>
    public interface IUserPersonReviewRepository
    {
        /// <summary>
        /// 指定ユーザーの指定人物のレビューを取得します。存在しない場合は null を返します。
        /// </summary>
        Task<UserPersonReview?> GetAsync(Guid userId, long personId);

        /// <summary>
        /// 指定ユーザーの複数人物のレビューを一括取得します。人物IDをキー、評価点数を値とする辞書を返します。
        /// </summary>
        Task<Dictionary<long, int>> GetByPersonIdsAsync(Guid userId, IEnumerable<long> personIds);

        /// <summary>
        /// レビューを追加または更新します（Upsert）。
        /// </summary>
        Task<UserPersonReview> UpsertAsync(UserPersonReview review);

        /// <summary>
        /// レビューを削除します。存在しない場合は何もしません。
        /// </summary>
        Task DeleteAsync(Guid userId, long personId);
    }
}
