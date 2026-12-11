namespace MovieRegistry.Catalog.API.Application.Options
{
    /// <summary>
    /// レビュースコア取り込みの設定値の基底クラス。提供元ごとに派生クラスを用意し、
    /// それぞれ独自の設定セクションへバインドする。既定値は取得方式（1 件ずつの API 呼び出しか、
    /// データセットの一括取得か）で異なるため、派生クラスがコンストラクタで指定する。
    /// 不正な値が設定されていても起動を失敗させず、正規化プロパティ側で既定値へフォールバックする。
    /// </summary>
    public abstract class ReviewScoreOptionsBase : ScheduledSyncOptions
    {
        private readonly TimeSpan _defaultPollingInterval;
        private readonly TimeSpan _defaultMaxRunDuration;
        private readonly int _defaultMaxMoviesPerRun;
        private readonly int _defaultRequestDelayMilliseconds;
        private readonly int _defaultMaxRetryCount;

        /// <param name="defaultPollingInterval">取り込み周期の既定値</param>
        /// <param name="defaultMaxRunDuration">1 回の実行時間上限の既定値</param>
        /// <param name="defaultMaxMoviesPerRun">1 回の実行で処理する映画数の既定値</param>
        /// <param name="defaultRequestDelayMilliseconds">リクエスト間隔の既定値（ミリ秒）</param>
        /// <param name="defaultMaxRetryCount">最大再試行回数の既定値</param>
        protected ReviewScoreOptionsBase(
            TimeSpan defaultPollingInterval,
            TimeSpan defaultMaxRunDuration,
            int defaultMaxMoviesPerRun,
            int defaultRequestDelayMilliseconds,
            int defaultMaxRetryCount)
        {
            _defaultPollingInterval = defaultPollingInterval;
            _defaultMaxRunDuration = defaultMaxRunDuration;
            _defaultMaxMoviesPerRun = defaultMaxMoviesPerRun;
            _defaultRequestDelayMilliseconds = defaultRequestDelayMilliseconds;
            _defaultMaxRetryCount = defaultMaxRetryCount;

            PollingInterval = defaultPollingInterval;
            MaxRunDuration = defaultMaxRunDuration;
            MaxMoviesPerRun = defaultMaxMoviesPerRun;
            RequestDelayMilliseconds = defaultRequestDelayMilliseconds;
            MaxRetryCount = defaultMaxRetryCount;
        }

        /// <summary>
        /// 取り込み周期。
        /// </summary>
        public TimeSpan PollingInterval { get; set; }

        /// <summary>
        /// 1 回の実行時間の上限。
        /// </summary>
        public TimeSpan MaxRunDuration { get; set; }

        /// <summary>
        /// 1 回の実行で処理する映画数の上限。
        /// </summary>
        public int MaxMoviesPerRun { get; set; }

        /// <summary>
        /// 外部サービスへのリクエスト間隔（ミリ秒）。
        /// </summary>
        public int RequestDelayMilliseconds { get; set; }

        /// <summary>
        /// 取得失敗時の最大再試行回数。
        /// </summary>
        public int MaxRetryCount { get; set; }

        /// <summary>
        /// 正規化済みの取り込み周期。0 以下の場合は既定値を返す。
        /// </summary>
        public override TimeSpan NormalizedPollingInterval
            => PollingInterval > TimeSpan.Zero ? PollingInterval : _defaultPollingInterval;

        /// <summary>
        /// 正規化済みの実行時間上限。0 以下の場合は既定値を返す。
        /// </summary>
        public TimeSpan NormalizedMaxRunDuration
            => MaxRunDuration > TimeSpan.Zero ? MaxRunDuration : _defaultMaxRunDuration;

        /// <summary>
        /// 正規化済みの映画数上限。0 以下の場合は既定値を返す。
        /// </summary>
        public int NormalizedMaxMoviesPerRun
            => MaxMoviesPerRun > 0 ? MaxMoviesPerRun : _defaultMaxMoviesPerRun;

        /// <summary>
        /// 正規化済みのリクエスト間隔（ミリ秒）。負の場合は既定値を返す（0 は待機なしとして許容する）。
        /// </summary>
        public int NormalizedRequestDelayMilliseconds
            => RequestDelayMilliseconds >= 0 ? RequestDelayMilliseconds : _defaultRequestDelayMilliseconds;

        /// <summary>
        /// 正規化済みの最大再試行回数。負の場合は既定値を返す（0 は再試行なしとして許容する）。
        /// </summary>
        public int NormalizedMaxRetryCount
            => MaxRetryCount >= 0 ? MaxRetryCount : _defaultMaxRetryCount;

        /// <summary>
        /// 設定セクションから値を読み込みます。解釈できない値は例外にせず既定値のまま残します。
        /// 標準の Bind は変換に失敗すると例外をスローし、取り込みが動かなくなるため使用しません。
        /// </summary>
        /// <param name="section">提供元ごとの設定セクション</param>
        public virtual void LoadFrom(IConfiguration section)
        {
            Enabled = ReadBool(section, nameof(Enabled), Enabled);
            PollingEnabled = ReadBool(section, nameof(PollingEnabled), PollingEnabled);
            RunOnStartup = ReadBool(section, nameof(RunOnStartup), RunOnStartup);
            PollingInterval = ReadTimeSpan(section, nameof(PollingInterval), PollingInterval);
            MaxRunDuration = ReadTimeSpan(section, nameof(MaxRunDuration), MaxRunDuration);
            MaxMoviesPerRun = ReadInt(section, nameof(MaxMoviesPerRun), MaxMoviesPerRun);
            RequestDelayMilliseconds = ReadInt(section, nameof(RequestDelayMilliseconds), RequestDelayMilliseconds);
            MaxRetryCount = ReadInt(section, nameof(MaxRetryCount), MaxRetryCount);
        }

        protected static bool ReadBool(IConfiguration section, string key, bool fallback)
            => ConfigurationValueReader.ReadBool(section, key, fallback);

        protected static int ReadInt(IConfiguration section, string key, int fallback)
            => ConfigurationValueReader.ReadInt(section, key, fallback);

        protected static TimeSpan ReadTimeSpan(IConfiguration section, string key, TimeSpan fallback)
            => ConfigurationValueReader.ReadTimeSpan(section, key, fallback);
    }
}
