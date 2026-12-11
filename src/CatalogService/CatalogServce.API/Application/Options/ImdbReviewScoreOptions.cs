namespace MovieRegistry.Catalog.API.Application.Options
{
    /// <summary>
    /// IMDb レビュースコア取り込みの設定値。設定ファイルの <c>ImdbReviewScore</c> セクションにバインドされる。
    /// 取り込み周期の考え方は TMDB と同一だが、IMDb は公式データセット（1 ファイル）を一括取得するため、
    /// 1 件ごとの待機は不要で、1 回の実行でできるだけ多くの映画を反映する既定値にしてある。
    /// </summary>
    public class ImdbReviewScoreOptions : ReviewScoreOptionsBase
    {
        /// <summary>取り込み周期の既定値（7 日）。TMDB と同一。</summary>
        public static readonly TimeSpan DefaultPollingInterval = TimeSpan.FromDays(7);

        /// <summary>1 回の実行時間上限の既定値（5 分）。データセットのダウンロードと解析を含む。</summary>
        public static readonly TimeSpan DefaultMaxRunDuration = TimeSpan.FromMinutes(5);

        /// <summary>
        /// 1 回の実行で処理する映画数の既定値。
        /// データセットは 1 回のダウンロードで全作品を含むため、実質的な上限は実行時間側で制御する。
        /// </summary>
        public const int DefaultMaxMoviesPerRun = 20000;

        /// <summary>リクエスト間隔の既定値（ミリ秒）。ダウンロードは 1 回のみのため待機しない。</summary>
        public const int DefaultRequestDelayMilliseconds = 0;

        /// <summary>最大再試行回数の既定値</summary>
        public const int DefaultMaxRetryCount = 3;

        /// <summary>データセット取得 1 回分の時間上限の既定値（5 分）</summary>
        public static readonly TimeSpan DefaultDatasetTimeout = TimeSpan.FromMinutes(5);

        public ImdbReviewScoreOptions()
            : base(
                DefaultPollingInterval,
                DefaultMaxRunDuration,
                DefaultMaxMoviesPerRun,
                DefaultRequestDelayMilliseconds,
                DefaultMaxRetryCount)
        {
        }

        /// <summary>
        /// データセットのダウンロードと解析 1 回分に許容する時間。既定は 5 分。
        /// 配信側が途中で応答を止めた場合に取り込みが止まり続けるのを防ぐための上限。
        /// </summary>
        public TimeSpan DatasetTimeout { get; set; } = DefaultDatasetTimeout;

        /// <summary>
        /// 正規化済みのデータセット取得の時間上限。0 以下の場合は既定値を返す。
        /// </summary>
        public TimeSpan NormalizedDatasetTimeout
            => DatasetTimeout > TimeSpan.Zero ? DatasetTimeout : DefaultDatasetTimeout;

        /// <inheritdoc />
        public override void LoadFrom(IConfiguration section)
        {
            base.LoadFrom(section);
            DatasetTimeout = ReadTimeSpan(section, nameof(DatasetTimeout), DatasetTimeout);
        }
    }
}
