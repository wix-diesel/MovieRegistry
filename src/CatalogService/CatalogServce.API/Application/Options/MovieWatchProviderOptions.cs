namespace MovieRegistry.Catalog.API.Application.Options
{
    /// <summary>
    /// 配信情報取り込みの設定値。設定ファイルの <c>MovieWatchProvider</c> セクションにバインドされる。
    /// レビュースコアと異なり登録時取得のキュー容量を持つため、独立したクラスとして定義する。
    /// 不正な値が設定されていても起動を失敗させず、正規化プロパティ側で既定値へフォールバックする。
    /// </summary>
    public class MovieWatchProviderOptions : ScheduledSyncOptions
    {
        /// <summary>映画登録時に配信情報の取得をキューへ投入するかどうか。</summary>
        public bool RunOnRegistration { get; set; } = true;

        /// <summary>映画登録時の配信情報取得が有効かどうか。</summary>
        public bool RegistrationEnabled => Enabled && RunOnRegistration;

        /// <summary>取り込み周期の既定値（30 日）</summary>
        public static readonly TimeSpan DefaultPollingInterval = TimeSpan.FromDays(30);

        /// <summary>1 回の実行時間上限の既定値（5 分）</summary>
        public static readonly TimeSpan DefaultMaxRunDuration = TimeSpan.FromMinutes(5);

        /// <summary>1 回の実行で処理する映画数の既定値</summary>
        public const int DefaultMaxMoviesPerRun = 500;

        /// <summary>リクエスト間隔の既定値（ミリ秒）</summary>
        public const int DefaultRequestDelayMilliseconds = 250;

        /// <summary>最大再試行回数の既定値</summary>
        public const int DefaultMaxRetryCount = 3;

        /// <summary>登録時取得キューの容量の既定値</summary>
        public const int DefaultRegistrationQueueCapacity = 500;

        /// <summary>
        /// 同じ映画を再取得するまでの最短間隔。
        /// </summary>
        public TimeSpan PollingInterval { get; set; } = DefaultPollingInterval;

        /// <summary>
        /// 1 回の実行時間の上限。
        /// </summary>
        public TimeSpan MaxRunDuration { get; set; } = DefaultMaxRunDuration;

        /// <summary>
        /// 1 回の実行で処理する映画数の上限。
        /// </summary>
        public int MaxMoviesPerRun { get; set; } = DefaultMaxMoviesPerRun;

        /// <summary>
        /// TMDB へのリクエスト間隔（ミリ秒）。
        /// </summary>
        public int RequestDelayMilliseconds { get; set; } = DefaultRequestDelayMilliseconds;

        /// <summary>
        /// 取得失敗時の最大再試行回数。
        /// </summary>
        public int MaxRetryCount { get; set; } = DefaultMaxRetryCount;

        /// <summary>
        /// 登録時取得キューの容量。満杯時は投入せず通常の取り込みに委ねる。
        /// </summary>
        public int RegistrationQueueCapacity { get; set; } = DefaultRegistrationQueueCapacity;

        /// <summary>
        /// 正規化済みの取り込み周期。0 以下の場合は既定値を返す。
        /// </summary>
        public override TimeSpan NormalizedPollingInterval
            => PollingInterval > TimeSpan.Zero ? PollingInterval : DefaultPollingInterval;

        /// <summary>
        /// 正規化済みの実行時間上限。0 以下の場合は既定値を返す。
        /// </summary>
        public TimeSpan NormalizedMaxRunDuration
            => MaxRunDuration > TimeSpan.Zero ? MaxRunDuration : DefaultMaxRunDuration;

        /// <summary>
        /// 正規化済みの映画数上限。0 以下の場合は既定値を返す。
        /// </summary>
        public int NormalizedMaxMoviesPerRun
            => MaxMoviesPerRun > 0 ? MaxMoviesPerRun : DefaultMaxMoviesPerRun;

        /// <summary>
        /// 正規化済みのリクエスト間隔（ミリ秒）。負の場合は既定値を返す（0 は待機なしとして許容する）。
        /// </summary>
        public int NormalizedRequestDelayMilliseconds
            => RequestDelayMilliseconds >= 0 ? RequestDelayMilliseconds : DefaultRequestDelayMilliseconds;

        /// <summary>
        /// 正規化済みの最大再試行回数。負の場合は既定値を返す（0 は再試行なしとして許容する）。
        /// </summary>
        public int NormalizedMaxRetryCount
            => MaxRetryCount >= 0 ? MaxRetryCount : DefaultMaxRetryCount;

        /// <summary>
        /// 正規化済みのキュー容量。0 以下の場合は既定値を返す。
        /// </summary>
        public int NormalizedRegistrationQueueCapacity
            => RegistrationQueueCapacity > 0 ? RegistrationQueueCapacity : DefaultRegistrationQueueCapacity;

        /// <summary>
        /// 設定セクションから値を読み込みます。解釈できない値は例外にせず既定値のまま残し、警告ログを出します。
        /// 標準の Bind は変換に失敗すると例外をスローし、取り込みが動かなくなるため使用しません。
        /// </summary>
        /// <param name="section">MovieWatchProvider 設定セクション</param>
        /// <param name="logger">不正値を通知するロガー（省略可）</param>
        public void LoadFrom(IConfiguration section, ILogger? logger = null)
        {
            Enabled = ReadBool(section, logger, nameof(Enabled), Enabled);
            PollingEnabled = ReadBool(section, logger, nameof(PollingEnabled), PollingEnabled);
            RunOnStartup = ReadBool(section, logger, nameof(RunOnStartup), RunOnStartup);
            RunOnRegistration = ReadBool(section, logger, nameof(RunOnRegistration), RunOnRegistration);
            PollingInterval = ReadTimeSpan(section, logger, nameof(PollingInterval), PollingInterval);
            MaxRunDuration = ReadTimeSpan(section, logger, nameof(MaxRunDuration), MaxRunDuration);
            MaxMoviesPerRun = ReadInt(section, logger, nameof(MaxMoviesPerRun), MaxMoviesPerRun);
            RequestDelayMilliseconds = ReadInt(section, logger, nameof(RequestDelayMilliseconds), RequestDelayMilliseconds);
            MaxRetryCount = ReadInt(section, logger, nameof(MaxRetryCount), MaxRetryCount);
            RegistrationQueueCapacity = ReadInt(section, logger, nameof(RegistrationQueueCapacity), RegistrationQueueCapacity);
        }

        private static bool ReadBool(IConfiguration section, ILogger? logger, string key, bool fallback)
        {
            if (bool.TryParse(section[key], out var value))
            {
                return value;
            }

            WarnIfPresent(section, logger, key, fallback);
            return fallback;
        }

        private static int ReadInt(IConfiguration section, ILogger? logger, string key, int fallback)
        {
            if (int.TryParse(section[key], out var value))
            {
                return value;
            }

            WarnIfPresent(section, logger, key, fallback);
            return fallback;
        }

        private static TimeSpan ReadTimeSpan(IConfiguration section, ILogger? logger, string key, TimeSpan fallback)
        {
            if (TimeSpan.TryParse(section[key], out var value))
            {
                return value;
            }

            WarnIfPresent(section, logger, key, fallback);
            return fallback;
        }

        /// <summary>
        /// 設定値が指定されているのに解釈できなかった場合だけ警告ログを出します（未設定は正常）。
        /// </summary>
        private static void WarnIfPresent(IConfiguration section, ILogger? logger, string key, object? fallback)
        {
            var raw = section[key];
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            logger?.LogWarning(
                "MovieWatchProvider:{Key} の値 '{Value}' を解釈できないため、既定値 {Fallback} で続行します。",
                key, raw, fallback);
        }
    }
}
