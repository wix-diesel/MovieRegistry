namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// 映画ごとの配信情報の取得状態。行が存在しないことは「一度も取得を試みていない」を意味する。
    /// 配信サービス行は全置換で消えるため、日時と視聴ページ URL はこちらで一元管理する。
    /// </summary>
    public class MovieWatchProviderState
    {
        /// <summary>
        /// 対象となる映画の Id（主キー兼外部キー）
        /// </summary>
        public long MovieId { get; set; }

        /// <summary>
        /// 映画へのナビゲーションプロパティ
        /// </summary>
        public Movie? Movie { get; set; }

        /// <summary>
        /// 最終取得成功日時（UTC）。配信 0 件の成功時も更新する。取得失敗時は更新しない
        /// </summary>
        public DateTime? FetchedAt { get; set; }

        /// <summary>
        /// 最終試行日時（UTC）。成功・失敗を問わず更新する。中断時は更新しない
        /// </summary>
        public DateTime AttemptedAt { get; set; }

        /// <summary>
        /// TMDB の視聴ページ URL。取得できない場合は null
        /// </summary>
        public string? WatchPageUrl { get; set; }
    }
}
