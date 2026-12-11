namespace MovieRegistry.Catalog.API.Application.Options
{
    /// <summary>
    /// Wikidata 経由の外部リンク取り込み設定。
    /// レビュースコアと異なり値が変動しないため、対象は「未解決のもの」だけで周期も長く取る。
    /// 不正な値が設定されていても起動を失敗させず、正規化プロパティ側で既定値へフォールバックする。
    /// </summary>
    public class WikidataLinkOptions : ScheduledSyncOptions
    {
        private static readonly TimeSpan DefaultPollingInterval = TimeSpan.FromDays(7);
        private static readonly TimeSpan DefaultMaxRunDuration = TimeSpan.FromMinutes(10);
        private static readonly TimeSpan DefaultRequestTimeout = TimeSpan.FromSeconds(90);
        private const int DefaultMaxTargetsPerRun = 20000;
        private const int DefaultBatchSize = 200;
        private const int DefaultRequestDelayMilliseconds = 1000;
        private const int DefaultMaxRetryCount = 3;

        /// <summary>
        /// Wikipedia 記事を採用する言語の既定優先順位。ja に記事がなければ en を使う。
        /// </summary>
        private static readonly IReadOnlyList<string> DefaultLanguagePriority = new[] { "ja", "en" };

        /// <summary>
        /// 取り込み周期。
        /// </summary>
        public TimeSpan PollingInterval { get; set; } = DefaultPollingInterval;

        /// <summary>
        /// 1 回の実行時間の上限。
        /// </summary>
        public TimeSpan MaxRunDuration { get; set; } = DefaultMaxRunDuration;

        /// <summary>
        /// 1 回のリクエストに許容する時間。
        /// </summary>
        public TimeSpan RequestTimeout { get; set; } = DefaultRequestTimeout;

        /// <summary>
        /// 1 回の実行で処理する対象（映画・人物それぞれ）の上限。
        /// </summary>
        public int MaxTargetsPerRun { get; set; } = DefaultMaxTargetsPerRun;

        /// <summary>
        /// 1 クエリにまとめる IMDb ID の件数。増やしすぎるとクエリがタイムアウトする。
        /// </summary>
        public int BatchSize { get; set; } = DefaultBatchSize;

        /// <summary>
        /// クエリ間の待機時間（ミリ秒）。Wikidata Query Service は直列アクセスを前提とする。
        /// </summary>
        public int RequestDelayMilliseconds { get; set; } = DefaultRequestDelayMilliseconds;

        /// <summary>
        /// 取得失敗時の最大再試行回数。
        /// </summary>
        public int MaxRetryCount { get; set; } = DefaultMaxRetryCount;

        /// <summary>
        /// Wikipedia 記事を採用する言語の優先順位（カンマ区切りで設定する）。
        /// </summary>
        public IReadOnlyList<string> LanguagePriority { get; set; } = DefaultLanguagePriority;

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
        /// 正規化済みのリクエストタイムアウト。0 以下の場合は既定値を返す。
        /// </summary>
        public TimeSpan NormalizedRequestTimeout
            => RequestTimeout > TimeSpan.Zero ? RequestTimeout : DefaultRequestTimeout;

        /// <summary>
        /// 正規化済みの対象件数上限。0 以下の場合は既定値を返す。
        /// </summary>
        public int NormalizedMaxTargetsPerRun
            => MaxTargetsPerRun > 0 ? MaxTargetsPerRun : DefaultMaxTargetsPerRun;

        /// <summary>
        /// 正規化済みのバッチサイズ。0 以下の場合は既定値を返し、上限は 500 に丸める。
        /// </summary>
        public int NormalizedBatchSize
            => BatchSize > 0 ? Math.Min(BatchSize, 500) : DefaultBatchSize;

        /// <summary>
        /// 正規化済みのクエリ間隔（ミリ秒）。負の場合は既定値を返す（0 は待機なしとして許容する）。
        /// </summary>
        public int NormalizedRequestDelayMilliseconds
            => RequestDelayMilliseconds >= 0 ? RequestDelayMilliseconds : DefaultRequestDelayMilliseconds;

        /// <summary>
        /// 正規化済みの最大再試行回数。負の場合は既定値を返す（0 は再試行なしとして許容する）。
        /// </summary>
        public int NormalizedMaxRetryCount
            => MaxRetryCount >= 0 ? MaxRetryCount : DefaultMaxRetryCount;

        /// <summary>
        /// 正規化済みの言語優先順位。空の場合は既定値を返す。
        /// </summary>
        public IReadOnlyList<string> NormalizedLanguagePriority
            => LanguagePriority.Count > 0 ? LanguagePriority : DefaultLanguagePriority;

        /// <summary>
        /// 設定セクションから値を読み込みます。解釈できない値は例外にせず既定値のまま残します。
        /// </summary>
        /// <param name="section">WikidataLink 設定セクション</param>
        public void LoadFrom(IConfiguration section)
        {
            Enabled = ConfigurationValueReader.ReadBool(section, nameof(Enabled), Enabled);
            PollingEnabled = ConfigurationValueReader.ReadBool(section, nameof(PollingEnabled), PollingEnabled);
            RunOnStartup = ConfigurationValueReader.ReadBool(section, nameof(RunOnStartup), RunOnStartup);
            PollingInterval = ConfigurationValueReader.ReadTimeSpan(section, nameof(PollingInterval), PollingInterval);
            MaxRunDuration = ConfigurationValueReader.ReadTimeSpan(section, nameof(MaxRunDuration), MaxRunDuration);
            RequestTimeout = ConfigurationValueReader.ReadTimeSpan(section, nameof(RequestTimeout), RequestTimeout);
            MaxTargetsPerRun = ConfigurationValueReader.ReadInt(section, nameof(MaxTargetsPerRun), MaxTargetsPerRun);
            BatchSize = ConfigurationValueReader.ReadInt(section, nameof(BatchSize), BatchSize);
            RequestDelayMilliseconds = ConfigurationValueReader.ReadInt(section, nameof(RequestDelayMilliseconds), RequestDelayMilliseconds);
            MaxRetryCount = ConfigurationValueReader.ReadInt(section, nameof(MaxRetryCount), MaxRetryCount);
            LanguagePriority = ParseLanguagePriority(section[nameof(LanguagePriority)]) ?? LanguagePriority;
        }

        /// <summary>
        /// カンマ区切りの言語コードを配列へ分解します。有効な要素がない場合は null を返します。
        /// </summary>
        private static IReadOnlyList<string>? ParseLanguagePriority(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var languages = value
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(language => language.ToLowerInvariant())
                .Distinct()
                .ToArray();

            return languages.Length > 0 ? languages : null;
        }
    }
}
