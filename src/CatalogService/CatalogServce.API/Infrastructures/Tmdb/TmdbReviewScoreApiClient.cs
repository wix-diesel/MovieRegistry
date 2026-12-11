using System.Net;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Infrastructures.ReviewScores;

namespace MovieRegistry.Catalog.API.Infrastructures.Tmdb
{
    /// <summary>
    /// TMDB API v3 からレビュースコアを取得するクライアント。
    /// </summary>
    public class TmdbReviewScoreApiClient : ReviewScoreApiClientBase, ITmdbReviewScoreApiClient
    {
        private const string DefaultBaseUrl = "https://api.themoviedb.org/3";

        private readonly IOptions<TmdbReviewScoreOptions> _options;
        private readonly string _apiKey;

        public TmdbReviewScoreApiClient(
            HttpClient httpClient,
            IConfiguration configuration,
            IOptions<TmdbReviewScoreOptions> options,
            ILogger<TmdbReviewScoreApiClient> logger)
            : base(httpClient, logger)
        {
            _options = options;
            _apiKey = configuration["Tmdb:ApiKey"] ?? string.Empty;

            EnsureBaseAddress(configuration["Tmdb:BaseUrl"], DefaultBaseUrl);
        }

        /// <inheritdoc />
        protected override string ProviderName => "TMDB";

        /// <inheritdoc />
        protected override int MaxRetryCount => _options.Value.NormalizedMaxRetryCount;

        /// <summary>
        /// 1 件分の応答は小さいが、ResponseHeadersRead では本文の読み取りに HttpClient.Timeout が
        /// 効かないため、ここで上限を設ける。
        /// </summary>
        protected override TimeSpan RequestTimeout => TimeSpan.FromSeconds(30);

        /// <inheritdoc />
        protected override Exception CreateAuthenticationException(HttpStatusCode statusCode)
            => new TmdbAuthenticationException(
                $"TMDB の認証に失敗しました（HTTP {(int)statusCode}）。Tmdb:ApiKey の設定を確認してください。");

        /// <summary>
        /// 指定した TMDB ID の作品のレビュースコアを取得します。取得できない場合は null を返します。
        /// </summary>
        public Task<TmdbReviewScoreResponse?> GetReviewScoreAsync(string tmdbId, CancellationToken cancellationToken)
        {
            // 相対パスの先頭にスラッシュを付けない（付けるとベース URL のパス部分が捨てられる）
            var requestUri = $"movie/{Uri.EscapeDataString(tmdbId)}?api_key={Uri.EscapeDataString(_apiKey)}";
            return GetJsonWithRetryAsync<TmdbReviewScoreResponse>(requestUri, tmdbId, cancellationToken);
        }

    }
}
