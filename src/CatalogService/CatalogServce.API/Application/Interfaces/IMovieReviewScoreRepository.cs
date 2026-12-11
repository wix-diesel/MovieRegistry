using MovieRegistry.Catalog.API.Application.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// 外部サービスのレビュースコアの読み書きを行うリポジトリのインターフェース。
    /// </summary>
    public interface IMovieReviewScoreRepository
    {
        /// <summary>
        /// 指定提供元の外部 ID を持ち、かつスコア未取得または最終取得日時が期限切れの映画を取得します。
        /// 最終取得日時の昇順（未取得を先頭）で最大 <paramref name="limit"/> 件を返します。
        /// </summary>
        /// <param name="provider">対象の提供元</param>
        /// <param name="threshold">この日時以前に取得した行を期限切れとみなす</param>
        /// <param name="limit">取得する最大件数</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task<List<ReviewScoreTarget>> GetStaleTargetsAsync(ExternalProvider provider, DateTime threshold, int limit, CancellationToken cancellationToken);

        /// <summary>
        /// スコアを追加または更新します。戻り値はスコアまたは投票数が変化したかどうかで、
        /// キャッシュ無効化の要否判定に使用します。
        /// </summary>
        /// <param name="movieId">対象映画の内部 Id</param>
        /// <param name="provider">スコアの提供元</param>
        /// <param name="score">平均評価</param>
        /// <param name="voteCount">投票数</param>
        /// <param name="fetchedAt">取得日時（UTC）</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task<bool> UpsertAsync(long movieId, ExternalProvider provider, decimal score, int voteCount, DateTime fetchedAt, CancellationToken cancellationToken);
    }
}
