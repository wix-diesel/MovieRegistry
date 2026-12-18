using MovieRegistry.Catalog.API.Application.Options;

namespace MovieRegistry.Catalog.API.Application.Background
{
    /// <summary>
    /// アプリケーション起動時とその後の一定周期で取り込みを実行するバックグラウンドサービスの共通実装。
    /// スケジューリング（有効判定・起動時の 1 回実行・周期実行・例外の握り潰し）だけを担い、
    /// 何を取得して何を保存するかは派生クラスに委ねる。
    /// </summary>
    public abstract class PollingBackgroundServiceBase : BackgroundService
    {
        private readonly ILogger _logger;
        private readonly TimeProvider _timeProvider;

        protected PollingBackgroundServiceBase(ILogger logger, TimeProvider timeProvider)
        {
            _logger = logger;
            _timeProvider = timeProvider;
        }

        /// <summary>
        /// ログに出力する取り込みの表示名（例: TMDB レビュースコア、Wikidata 外部リンク、配信情報）。
        /// </summary>
        protected abstract string WorkloadName { get; }

        /// <summary>同期の設定セクション名。</summary>
        protected abstract string ConfigurationSection { get; }

        /// <summary>同期の有効化とスケジュールの設定。</summary>
        protected abstract ScheduledSyncOptions Options { get; }

        /// <summary>
        /// 有効判定の後、取り込みを開始してよいかを追加で判定します。
        /// 開始できない場合は理由を記録したうえで false を返してください。既定では常に開始します。
        /// </summary>
        protected virtual bool CanStart() => true;

        /// <summary>取り込みを 1 回実行し、同期処理の成否を返します。</summary>
        protected abstract Task<bool> ExecuteOnceAsync(CancellationToken stoppingToken);

        /// <summary>ホスト内の周期設定に関係なく、対象の取り込みを 1 回だけ実行します。</summary>
        internal Task<bool> RunSingleSyncAsync(CancellationToken cancellationToken)
            => CanRunSync() ? ExecuteOnceAsync(cancellationToken) : Task.FromResult(false);

        /// <summary>起動時実行が有効なら 1 回実行し、その後は設定された周期で繰り返します。</summary>
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!Options.PollingEnabled || !CanRunSync())
            {
                return;
            }

            if (Options.RunOnStartup)
            {
                var startTimestamp = _timeProvider.GetTimestamp();
                _logger.LogInformation("起動時の同期処理を開始します。設定 {Section}", ConfigurationSection);
                await RunOnceAsync(stoppingToken).ConfigureAwait(false);
                _logger.LogInformation("起動時の同期処理が終了しました。設定 {Section}、経過 {ElapsedMilliseconds:F0} ms",
                    ConfigurationSection, _timeProvider.GetElapsedTime(startTimestamp).TotalMilliseconds);
            }

            using var timer = new PeriodicTimer(Options.NormalizedPollingInterval, _timeProvider);
            try
            {
                // 1 回分の実行が完了するまで次の周期を開始しない（実行が重複しない）
                while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
                {
                    await RunOnceAsync(stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // アプリ停止時の正常な終了
            }
        }

        private bool CanRunSync()
        {
            if (!Options.Enabled)
            {
                _logger.LogWarning("{Section}:Enabled が false のため、{Workload}の取り込みを開始しません。",
                    ConfigurationSection, WorkloadName);
                return false;
            }

            return CanStart();
        }

        /// <summary>
        /// 取り込みを 1 回実行します。1 回の失敗でループを終了させないため、例外はここで握りつぶします。
        /// </summary>
        private async Task RunOnceAsync(CancellationToken stoppingToken)
        {
            try
            {
                await ExecuteOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // アプリ停止時の正常な終了。保存済み分はそのまま残る
                _logger.LogInformation("アプリケーションの停止により、{Workload}の取り込みを中断しました。", WorkloadName);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "{Workload}の取り込みで想定外のエラーが発生しました。次回の周期で再試行します。", WorkloadName);
            }
        }
    }
}
