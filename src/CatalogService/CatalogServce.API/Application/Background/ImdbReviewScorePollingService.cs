using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;

namespace MovieRegistry.Catalog.API.Application.Background
{
    /// <summary>
    /// アプリケーション起動時とその後の一定周期で IMDb レビュースコアを取り込むバックグラウンドサービス。
    /// 周期・起動時実行・再取得抑止の挙動は TMDB と同一仕様。
    /// 取得元は認証不要の公開データセットのため、API キーの確認は行わない。
    /// </summary>
    public class ImdbReviewScorePollingService : ReviewScorePollingServiceBase<IImdbReviewScoreService>
    {
        private readonly IOptions<ImdbReviewScoreOptions> _options;

        /// <summary>同期サービスと実行設定を受け取ります。</summary>
        public ImdbReviewScorePollingService(
            ILogger<ImdbReviewScorePollingService> logger,
            IServiceScopeFactory scopeFactory,
            IOptions<ImdbReviewScoreOptions> options,
            IConfiguration configuration,
            TimeProvider timeProvider)
            : base(logger, scopeFactory, configuration, timeProvider)
        {
            _options = options;
        }

        /// <inheritdoc />
        protected override string ProviderName => "IMDb";

        /// <inheritdoc />
        protected override ReviewScoreOptionsBase Options => _options.Value;

        /// <inheritdoc />
        protected override string ConfigurationSection => "ImdbReviewScore";

        /// <inheritdoc />
        protected override string? ApiKeyConfigurationKey => null;
    }
}
