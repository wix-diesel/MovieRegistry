namespace MovieRegistry.Catalog.API.Application.Options
{
    /// <summary>
    /// TMDB レビュースコア取り込みの設定値。設定ファイルの <c>TmdbReviewScore</c> セクションにバインドされる。
    /// 映画 1 件ごとに API を呼ぶため、件数上限とリクエスト間隔で流量を抑える。
    /// </summary>
    public class TmdbReviewScoreOptions : ReviewScoreOptionsBase
    {
        /// <summary>取り込み周期の既定値（7 日）</summary>
        public static readonly TimeSpan DefaultPollingInterval = TimeSpan.FromDays(7);

        /// <summary>1 回の実行時間上限の既定値（2 分）</summary>
        public static readonly TimeSpan DefaultMaxRunDuration = TimeSpan.FromMinutes(2);

        /// <summary>1 回の実行で処理する映画数の既定値</summary>
        public const int DefaultMaxMoviesPerRun = 500;

        /// <summary>リクエスト間隔の既定値（ミリ秒）</summary>
        public const int DefaultRequestDelayMilliseconds = 250;

        /// <summary>最大再試行回数の既定値</summary>
        public const int DefaultMaxRetryCount = 3;

        public TmdbReviewScoreOptions()
            : base(
                DefaultPollingInterval,
                DefaultMaxRunDuration,
                DefaultMaxMoviesPerRun,
                DefaultRequestDelayMilliseconds,
                DefaultMaxRetryCount)
        {
        }
    }
}
