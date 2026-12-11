using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;

namespace MovieRegistry.Catalog.API.Application.Background
{
    /// <summary>
    /// アプリケーション起動時とその後の一定周期でレビュースコアを取り込むバックグラウンドサービスの共通実装。
    /// スケジューリングは <see cref="PollingBackgroundServiceBase"/> に委ね、
    /// ここでは API キーの事前確認と取り込みサービスの呼び出しだけを担う。
    /// </summary>
    /// <typeparam name="TService">取り込みを実行するサービスの型</typeparam>
    public abstract class ReviewScorePollingServiceBase<TService> : PollingBackgroundServiceBase
        where TService : notnull, IReviewScoreSyncService
    {
        private readonly ILogger _logger;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IConfiguration _configuration;

        protected ReviewScorePollingServiceBase(
            ILogger logger,
            IServiceScopeFactory scopeFactory,
            IConfiguration configuration,
            TimeProvider timeProvider)
            : base(logger, timeProvider)
        {
            _logger = logger;
            _scopeFactory = scopeFactory;
            _configuration = configuration;
        }

        /// <summary>
        /// ログに出力する提供元の表示名（例: TMDB、IMDb）。
        /// </summary>
        protected abstract string ProviderName { get; }

        /// <summary>
        /// 取り込み設定。
        /// </summary>
        protected abstract override ReviewScoreOptionsBase Options { get; }

        /// <summary>
        /// 取得に必要な API キーの設定キー（例: Tmdb:ApiKey）。未設定なら取り込みを開始しない。
        /// 認証が不要な提供元は null を返す。
        /// </summary>
        protected abstract string? ApiKeyConfigurationKey { get; }

        /// <inheritdoc />
        protected override string WorkloadName => $"{ProviderName} レビュースコア";

        /// <summary>
        /// API キーが未設定の場合は取り込みを開始しません。
        /// </summary>
        protected override bool CanStart()
        {
            var apiKeyConfigurationKey = ApiKeyConfigurationKey;
            if (!string.IsNullOrEmpty(apiKeyConfigurationKey)
                && string.IsNullOrWhiteSpace(_configuration[apiKeyConfigurationKey]))
            {
                _logger.LogWarning("{Key} が未設定のため、{ProviderName} レビュースコアの取り込みを開始しません。",
                    apiKeyConfigurationKey, ProviderName);
                return false;
            }

            return true;
        }

        /// <inheritdoc />
        protected override async Task<bool> ExecuteOnceAsync(CancellationToken stoppingToken)
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var service = scope.ServiceProvider.GetRequiredService<TService>();
            var result = await service.SyncAsync(stoppingToken).ConfigureAwait(false);

            if (!result.IsSuccessful)
            {
                _logger.LogError(result.Error, "{ProviderName} レビュースコアの取り込みに失敗しました。", ProviderName);
            }

            return result.IsSuccessful;
        }
    }
}
