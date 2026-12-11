using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;

namespace MovieRegistry.Catalog.API.Application.Background
{
    /// <summary>
    /// アプリケーション起動時とその後の一定周期で TMDB レビュースコアを取り込むバックグラウンドサービス。
    /// </summary>
    public class TmdbReviewScorePollingService : ReviewScorePollingServiceBase<ITmdbReviewScoreService>
    {
        private readonly IOptions<TmdbReviewScoreOptions> _options;

        /// <summary>同期サービスと実行設定を受け取ります。</summary>
        public TmdbReviewScorePollingService(
            ILogger<TmdbReviewScorePollingService> logger,
            IServiceScopeFactory scopeFactory,
            IOptions<TmdbReviewScoreOptions> options,
            IConfiguration configuration,
            TimeProvider timeProvider)
            : base(logger, scopeFactory, configuration, timeProvider)
        {
            _options = options;
        }

        /// <inheritdoc />
        protected override string ProviderName => "TMDB";

        /// <inheritdoc />
        protected override ReviewScoreOptionsBase Options => _options.Value;

        /// <inheritdoc />
        protected override string ConfigurationSection => "TmdbReviewScore";

        /// <inheritdoc />
        protected override string? ApiKeyConfigurationKey => "Tmdb:ApiKey";
    }
}
