using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;

namespace MovieRegistry.Catalog.API.Application.Background
{
    /// <summary>
    /// アプリケーション起動時とその後の一定周期で Wikidata から外部リンクを取り込むバックグラウンドサービス。
    /// 取得できる値は変動しないため、レビュースコアより長い周期を既定とする。
    /// </summary>
    public class WikidataLinkPollingService : PollingBackgroundServiceBase
    {
        private readonly ILogger<WikidataLinkPollingService> _logger;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IOptions<WikidataLinkOptions> _options;

        /// <summary>同期サービスと実行設定を受け取ります。</summary>
        public WikidataLinkPollingService(
            ILogger<WikidataLinkPollingService> logger,
            IServiceScopeFactory scopeFactory,
            IOptions<WikidataLinkOptions> options,
            TimeProvider timeProvider)
            : base(logger, timeProvider)
        {
            _logger = logger;
            _scopeFactory = scopeFactory;
            _options = options;
        }

        /// <inheritdoc />
        protected override string WorkloadName => "Wikidata 外部リンク";

        /// <inheritdoc />
        protected override string ConfigurationSection => "WikidataLink";

        /// <inheritdoc />
        protected override ScheduledSyncOptions Options => _options.Value;

        /// <inheritdoc />
        protected override async Task<bool> ExecuteOnceAsync(CancellationToken stoppingToken)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IWikidataLinkSyncService>();
            var result = await service.SyncAsync(stoppingToken).ConfigureAwait(false);

            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "Wikidata 外部リンクの取り込みに失敗しました。");
            }

            return result.IsSuccessful;
        }
    }
}
