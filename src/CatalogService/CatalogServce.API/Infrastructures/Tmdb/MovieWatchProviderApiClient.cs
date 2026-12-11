using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Infrastructures.ReviewScores;

namespace MovieRegistry.Catalog.API.Infrastructures.Tmdb
{
    /// <summary>
    /// TMDB API v3 から映画の配信情報（watch/providers）を取得するクライアント。
    /// </summary>
    public class MovieWatchProviderApiClient : ReviewScoreApiClientBase, IMovieWatchProviderApiClient
    {
        private const string DefaultBaseUrl = "https://api.themoviedb.org/3";

        /// <summary>取り込み対象のリージョン（日本固定）</summary>
        private const string RegionCode = "JP";

        private readonly IOptions<MovieWatchProviderOptions> _options;
        private readonly string _apiKey;

        public MovieWatchProviderApiClient(
            HttpClient httpClient,
            IConfiguration configuration,
            IOptions<MovieWatchProviderOptions> options,
            ILogger<MovieWatchProviderApiClient> logger)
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

        /// <inheritdoc />
        public async Task<WatchProviderFetchResult?> GetWatchProvidersAsync(string tmdbId, CancellationToken cancellationToken)
        {
            // 相対パスの先頭にスラッシュを付けない（付けるとベース URL のパス部分が捨てられる）
            var requestUri = $"movie/{Uri.EscapeDataString(tmdbId)}/watch/providers?api_key={Uri.EscapeDataString(_apiKey)}";
            var response = await GetJsonWithRetryAsync<TmdbWatchProvidersResponse>(requestUri, tmdbId, cancellationToken)
                .ConfigureAwait(false);

            if (response is null)
            {
                // 取得失敗。呼び出し元は既存の配信情報を保持する
                return null;
            }

            // 日本の配信情報がない場合も「取得成功・配信 0 件」として扱う
            if (response.Results is null
                || !response.Results.TryGetValue(RegionCode, out var region)
                || region is null)
            {
                return new WatchProviderFetchResult(null, Array.Empty<WatchProviderOffer>());
            }

            return new WatchProviderFetchResult(region.Link, region.ToOffers());
        }

        /// <summary>
        /// TMDB の配信情報応答。使用するのは日本（JP）のみで、他のリージョンは読み捨てる。
        /// </summary>
        private class TmdbWatchProvidersResponse
        {
            /// <summary>
            /// リージョンごとの配信情報。キーは ISO 3166-1 の国コード
            /// </summary>
            [JsonPropertyName("results")]
            public Dictionary<string, TmdbWatchProviderRegion>? Results { get; set; }
        }

        /// <summary>
        /// リージョン 1 件分の配信情報。既知のキーは固定プロパティで受け、
        /// TMDB が将来追加する未知のキーは <see cref="AdditionalOffers"/> で取りこぼさずに受ける。
        /// </summary>
        private class TmdbWatchProviderRegion
        {
            /// <summary>視聴ページ URL（映画 1 件につき 1 つ）</summary>
            [JsonPropertyName("link")]
            public string? Link { get; set; }

            [JsonPropertyName("flatrate")]
            public List<TmdbWatchProviderItem>? Flatrate { get; set; }

            [JsonPropertyName("free")]
            public List<TmdbWatchProviderItem>? Free { get; set; }

            [JsonPropertyName("ads")]
            public List<TmdbWatchProviderItem>? Ads { get; set; }

            [JsonPropertyName("rent")]
            public List<TmdbWatchProviderItem>? Rent { get; set; }

            [JsonPropertyName("buy")]
            public List<TmdbWatchProviderItem>? Buy { get; set; }

            /// <summary>
            /// 既知のキー以外の提供形態（flatrate_and_buy など）
            /// </summary>
            [JsonExtensionData]
            public Dictionary<string, JsonElement>? AdditionalOffers { get; set; }

            /// <summary>
            /// 既知キーと未知キーを 1 つのリストへ正規化します。
            /// </summary>
            public IReadOnlyList<WatchProviderOffer> ToOffers()
            {
                var offers = new List<WatchProviderOffer>();

                AddRange(offers, "flatrate", Flatrate);
                AddRange(offers, "free", Free);
                AddRange(offers, "ads", Ads);
                AddRange(offers, "rent", Rent);
                AddRange(offers, "buy", Buy);

                if (AdditionalOffers is null)
                {
                    return offers;
                }

                foreach (var (offerType, element) in AdditionalOffers)
                {
                    if (element.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    List<TmdbWatchProviderItem>? items;
                    try
                    {
                        items = element.Deserialize<List<TmdbWatchProviderItem>>();
                    }
                    catch (JsonException)
                    {
                        // 想定と異なる形の配列は読み捨てる（他の提供形態の取り込みは継続する）
                        continue;
                    }

                    AddRange(offers, offerType, items);
                }

                return offers;
            }

            private static void AddRange(List<WatchProviderOffer> offers, string offerType, List<TmdbWatchProviderItem>? items)
            {
                if (items is null)
                {
                    return;
                }

                foreach (var item in items)
                {
                    offers.Add(new WatchProviderOffer(
                        offerType,
                        item.ProviderId,
                        item.ProviderName ?? string.Empty,
                        item.LogoPath,
                        item.DisplayPriority));
                }
            }
        }

        /// <summary>
        /// 配信サービス 1 件分の応答。
        /// </summary>
        private class TmdbWatchProviderItem
        {
            [JsonPropertyName("provider_id")]
            public int ProviderId { get; set; }

            [JsonPropertyName("provider_name")]
            public string? ProviderName { get; set; }

            [JsonPropertyName("logo_path")]
            public string? LogoPath { get; set; }

            [JsonPropertyName("display_priority")]
            public int DisplayPriority { get; set; }
        }
    }
}
