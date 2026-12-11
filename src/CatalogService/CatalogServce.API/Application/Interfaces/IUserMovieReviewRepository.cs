using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// ユーザーの映画レビュー（評価）リポジトリのインターフェース。
    /// </summary>
    public interface IUserMovieReviewRepository
    {
        /// <summary>
        /// 指定ユーザーの指定映画のレビューを取得します。存在しない場合は null を返します。
        /// </summary>
        Task<UserMovieReview?> GetAsync(Guid userId, long movieId);

        /// <summary>
        /// レビューを追加または更新します（Upsert）。
        /// </summary>
        Task<UserMovieReview> UpsertAsync(UserMovieReview review);

        /// <summary>
        /// 指定ユーザーの複数映画のレビューを一括取得します。映画IDをキー、評価点数を値とする辞書を返します。
        /// </summary>
        Task<Dictionary<long, int>> GetByMovieIdsAsync(Guid userId, IEnumerable<long> movieIds);

        /// <summary>
        /// レビューを削除します。存在しない場合は何もしません。
        /// </summary>
        Task DeleteAsync(Guid userId, long movieId);

        /// <summary>
        /// 指定ユーザーが投稿したレビューの総数を取得します。
        /// </summary>
        Task<int> CountByUserAsync(Guid userId);
    }
}
