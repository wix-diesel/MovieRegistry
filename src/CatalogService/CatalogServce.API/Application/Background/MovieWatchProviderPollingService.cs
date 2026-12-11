using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;

namespace MovieRegistry.Catalog.API.Application.Background
{
    /// <summary>
    /// アプリケーション起動時とその後の一定周期で TMDB から配信情報を取り込むバックグラウンドサービス。
    /// </summary>
    public class MovieWatchProviderPollingService : PollingBackgroundServiceBase
    {
        private readonly ILogger<MovieWatchProviderPollingService> _logger;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IOptions<MovieWatchProviderOptions> _options;
        private readonly IConfiguration _configuration;

        /// <summary>同期サービスと実行設定を受け取ります。</summary>
        public MovieWatchProviderPollingService(
            ILogger<MovieWatchProviderPollingService> logger,
            IServiceScopeFactory scopeFactory,
            IOptions<MovieWatchProviderOptions> options,
            IConfiguration configuration,
            TimeProvider timeProvider)
            : base(logger, timeProvider)
        {
            _logger = logger;
            _scopeFactory = scopeFactory;
            _options = options;
            _configuration = configuration;
        }

        /// <inheritdoc />
        protected override string WorkloadName => "配信情報";

        /// <inheritdoc />
        protected override string ConfigurationSection => "MovieWatchProvider";

        /// <inheritdoc />
        protected override ScheduledSyncOptions Options => _options.Value;

        /// <summary>
        /// API キーが未設定の場合は取り込みを開始しません。
        /// </summary>
        protected override bool CanStart()
        {
            if (string.IsNullOrWhiteSpace(_configuration["Tmdb:ApiKey"]))
            {
                _logger.LogWarning("Tmdb:ApiKey が未設定のため、配信情報の取り込みを開始しません。");
                return false;
            }

            return true;
        }

        /// <inheritdoc />
        protected override async Task<bool> ExecuteOnceAsync(CancellationToken stoppingToken)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<IMovieWatchProviderSyncService>();
            var result = await service.SyncAsync(stoppingToken).ConfigureAwait(false);

            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "配信情報の取り込みに失敗しました。");
            }

            return result.IsSuccessful;
        }
    }
}
