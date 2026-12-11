namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// 外部サービスから取得した映画のレビュースコア。映画1件・提供元1つにつき最大1件を保持する。
    /// 行が存在しないことは「未取得」を意味する。
    /// </summary>
    public class MovieReviewScore
    {
        /// <summary>
        /// スコアの対象となる映画の Id（複合主キーの一部・外部キー）
        /// </summary>
        public long MovieId { get; set; }

        /// <summary>
        /// スコアの提供元（複合主キーの一部）
        /// </summary>
        public ExternalProvider Provider { get; set; } = ExternalProvider.Unknown;

        /// <summary>
        /// 映画へのナビゲーションプロパティ
        /// </summary>
        public Movie? Movie { get; set; }

        /// <summary>
        /// 平均評価。TMDB の場合は 0.0〜10.0
        /// </summary>
        public decimal Score { get; set; }

        /// <summary>
        /// 投票数（0 以上）
        /// </summary>
        public int VoteCount { get; set; }

        /// <summary>
        /// 最終取得成功日時（UTC）
        /// </summary>
        public DateTime FetchedAt { get; set; }
    }
}
