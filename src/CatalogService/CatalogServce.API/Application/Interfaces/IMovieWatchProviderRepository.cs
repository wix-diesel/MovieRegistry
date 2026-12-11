using MovieRegistry.Catalog.API.Application.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// 配信情報に関するデータアクセスを提供するリポジトリのインターフェース。
    /// </summary>
    public interface IMovieWatchProviderRepository
    {
        /// <summary>
        /// TMDB の外部 ID を持ち、かつ未試行または最終試行日時が期限切れの映画を取得します。
        /// 最終試行日時の昇順（未試行を先頭）で最大 <paramref name="limit"/> 件を返します。
        /// </summary>
        /// <param name="threshold">この日時以前に試行した映画を対象とする</param>
        /// <param name="limit">取得する最大件数</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task<List<WatchProviderTarget>> GetStaleTargetsAsync(DateTime threshold, int limit, CancellationToken cancellationToken);

        /// <summary>
        /// 指定した映画の取り込み対象情報を取得します。TMDB の外部 ID を持たない場合は null を返します。
        /// </summary>
        /// <param name="movieId">対象映画の内部 Id</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task<WatchProviderTarget?> GetTargetAsync(long movieId, CancellationToken cancellationToken);

        /// <summary>
        /// 映画 1 件分の配信情報を取得結果で全置換し、状態行を更新します。
        /// 削除・挿入・状態行の更新は 1 つのトランザクションで確定します。
        /// </summary>
        /// <param name="movieId">対象映画の内部 Id</param>
        /// <param name="offers">保存する配信サービス（0 件なら配信情報を空にする）</param>
        /// <param name="watchPageUrl">視聴ページ URL。取得できない場合は null</param>
        /// <param name="fetchedAt">取得成功日時（UTC）</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        /// <returns>置換前後で内容が変化した場合は true</returns>
        Task<bool> ReplaceAsync(
            long movieId,
            IReadOnlyList<WatchProviderOffer> offers,
            string? watchPageUrl,
            DateTime fetchedAt,
            CancellationToken cancellationToken);

        /// <summary>
        /// 取得に失敗した映画について、最終試行日時のみを更新します。
        /// 既存の配信情報・最終取得日時・視聴ページ URL は保持します。
        /// </summary>
        /// <param name="movieId">対象映画の内部 Id</param>
        /// <param name="attemptedAt">試行日時（UTC）</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task MarkAttemptedAsync(long movieId, DateTime attemptedAt, CancellationToken cancellationToken);
    }
}
