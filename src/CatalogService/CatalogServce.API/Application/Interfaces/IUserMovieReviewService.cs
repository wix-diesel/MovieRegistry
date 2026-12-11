using DotNext;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// ユーザーの映画レビュー（評価）サービスのインターフェース。
    /// </summary>
    public interface IUserMovieReviewService
    {
        /// <summary>
        /// 指定ユーザーの指定映画のレビューを取得します。存在しない場合は null を返します。
        /// </summary>
        Task<Result<UserMovieReviewDto?>> GetAsync(Guid userId, long movieId);

        /// <summary>
        /// 指定ユーザーの複数映画のレビューを一括取得します。映画IDをキー、評価点数を値とする辞書を返します。
        /// </summary>
        Task<Result<Dictionary<long, int>>> GetByMovieIdsAsync(Guid userId, IEnumerable<long> movieIds);

        /// <summary>
        /// レビューを追加または更新します（Upsert）。
        /// </summary>
        Task<Result<UserMovieReviewDto>> UpsertAsync(Guid userId, long movieId, int rating);

        /// <summary>
        /// レビューを削除します。
        /// </summary>
        Task<Result<bool>> DeleteAsync(Guid userId, long movieId);
    }
}
