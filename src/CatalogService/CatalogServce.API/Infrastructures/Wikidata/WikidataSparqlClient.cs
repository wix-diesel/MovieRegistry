using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Infrastructures.ExternalApis;

namespace MovieRegistry.Catalog.API.Infrastructures.Wikidata
{
    /// <summary>
    /// Wikidata Query Service（SPARQL）から IMDb ID をキーに外部リンクを解決するクライアント。
    /// 1 クエリに複数の IMDb ID をまとめられるため、対象 1 件ごとにリクエストは発行しない。
    /// </summary>
    public partial class WikidataSparqlClient : ExternalApiClientBase, IWikidataSparqlClient
    {
        private const string DefaultEndpoint = "https://query.wikidata.org/sparql";
        private const string DefaultUserAgent = "MovieCollector/1.0";

        private readonly IOptions<WikidataLinkOptions> _options;
        private readonly ILogger<WikidataSparqlClient> _logger;
        private readonly Uri _endpoint;

        public WikidataSparqlClient(
            HttpClient httpClient,
            IConfiguration configuration,
            IOptions<WikidataLinkOptions> options,
            ILogger<WikidataSparqlClient> logger)
            : base(httpClient, logger)
        {
            _options = options;
            _logger = logger;

            var endpoint = configuration["Wikidata:SparqlEndpoint"];
            _endpoint = new Uri(string.IsNullOrWhiteSpace(endpoint) ? DefaultEndpoint : endpoint.Trim());

            // WDQS は HTTP ライブラリの既定 User-Agent を 403 で拒否するため、ツールを名乗る必要がある
            if (httpClient.DefaultRequestHeaders.UserAgent.Count == 0)
            {
                var userAgent = configuration["Wikidata:UserAgent"];
                // 設定値が User-Agent の書式を満たさなくても起動を失敗させない
                httpClient.DefaultRequestHeaders.TryAddWithoutValidation(
                    "User-Agent",
                    string.IsNullOrWhiteSpace(userAgent) ? DefaultUserAgent : userAgent.Trim());
            }
        }

        /// <inheritdoc />
        protected override string ProviderName => "Wikidata";

        /// <inheritdoc />
        protected override int MaxRetryCount => _options.Value.NormalizedMaxRetryCount;

        /// <inheritdoc />
        protected override TimeSpan RequestTimeout => _options.Value.NormalizedRequestTimeout;

        /// <summary>
        /// WDQS は認証を必要としないため、認証エラー用の例外は生成しません。
        /// </summary>
        protected override Exception? CreateAuthenticationException(HttpStatusCode statusCode) => null;

        /// <summary>
        /// 複数の IMDb ID をまとめて 1 クエリで問い合わせ、解決できた項目だけを返します。
        /// </summary>
        public async Task<IReadOnlyList<WikidataLookupResult>?> LookupAsync(
            WikidataTargetKind kind,
            IReadOnlyList<string> imdbIds,
            CancellationToken cancellationToken)
        {
            // 値をクエリ文字列に埋め込むため、IMDb ID の形式を満たすものだけを通す
            var validIds = imdbIds
                .Where(id => !string.IsNullOrWhiteSpace(id) && ImdbIdPattern().IsMatch(id.Trim()))
                .Select(id => id.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            if (validIds.Length == 0)
            {
                return Array.Empty<WikidataLookupResult>();
            }

            var languages = _options.Value.NormalizedLanguagePriority;
            var query = BuildQuery(kind, validIds, languages);

            var response = await SendWithRetryAsync(
                    () => CreateQueryRequest(query),
                    $"{kind} x{validIds.Length}",
                    (message, token) => message.Content.ReadFromJsonAsync<SparqlResponse>(token),
                    cancellationToken)
                .ConfigureAwait(false);

            if (response?.Results?.Bindings is null)
            {
                return null;
            }

            return ParseBindings(kind, response.Results.Bindings, languages);
        }

        /// <summary>
        /// SPARQL クエリを POST するリクエストを生成します。再試行のたびに新しいインスタンスが必要です。
        /// </summary>
        private HttpRequestMessage CreateQueryRequest(string query)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, _endpoint)
            {
                // クエリが長くなるため GET のクエリ文字列ではなく POST で送る
                Content = new FormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string, string>("query", query)
                })
            };

            request.Headers.Add("Accept", "application/sparql-results+json");
            return request;
        }

        /// <summary>
        /// IMDb ID の一覧から SPARQL クエリを組み立てます。
        /// </summary>
        /// <param name="kind">対象種別</param>
        /// <param name="imdbIds">形式検証済みの IMDb ID</param>
        /// <param name="languages">Wikipedia 記事を取得する言語</param>
        private static string BuildQuery(WikidataTargetKind kind, IReadOnlyList<string> imdbIds, IReadOnlyList<string> languages)
        {
            var builder = new StringBuilder();

            builder.Append("SELECT ?imdb ?item ?allcinema ?allmovie ?rottentomatoes ?metacritic");
            foreach (var language in languages)
            {
                builder.Append(" ?").Append(ArticleVariableName(language));
            }
            builder.AppendLine(" WHERE {");

            builder.Append("  VALUES ?imdb { ");
            foreach (var imdbId in imdbIds)
            {
                builder.Append('"').Append(imdbId).Append("\" ");
            }
            builder.AppendLine("}");

            // P345 = IMDb ID。作品にも人物にも同じプロパティが付く
            builder.AppendLine("  ?item wdt:P345 ?imdb .");

            foreach (var language in languages)
            {
                builder
                    .Append("  OPTIONAL { ?").Append(ArticleVariableName(language))
                    .Append(" schema:about ?item ; schema:isPartOf <https://").Append(language)
                    .AppendLine(".wikipedia.org/> . }");
            }

            // allcinema と AllMovie は作品用・人物用でプロパティが分かれている
            var allcinemaProperty = kind == WikidataTargetKind.Movie ? "P2465" : "P7214";
            var allmovieProperty = kind == WikidataTargetKind.Movie ? "P1562" : "P2019";

            builder.AppendLine($"  OPTIONAL {{ ?item wdt:{allcinemaProperty} ?allcinema . }}");
            builder.AppendLine($"  OPTIONAL {{ ?item wdt:{allmovieProperty} ?allmovie . }}");
            builder.AppendLine("  OPTIONAL { ?item wdt:P1258 ?rottentomatoes . }");
            builder.AppendLine("  OPTIONAL { ?item wdt:P1712 ?metacritic . }");
            builder.AppendLine("}");

            return builder.ToString();
        }

        /// <summary>
        /// 言語コードから SPARQL の変数名を作ります（ハイフンは変数名に使えないため置換する）。
        /// </summary>
        private static string ArticleVariableName(string language)
            => "article_" + language.Replace('-', '_');

        /// <summary>
        /// SPARQL の応答行を IMDb ID 単位の解決結果へ変換します。
        /// </summary>
        private IReadOnlyList<WikidataLookupResult> ParseBindings(
            WikidataTargetKind kind,
            IReadOnlyList<Dictionary<string, SparqlValue>> bindings,
            IReadOnlyList<string> languages)
        {
            var results = new List<WikidataLookupResult>();

            foreach (var group in bindings.GroupBy(binding => GetValue(binding, "imdb"), StringComparer.Ordinal))
            {
                if (string.IsNullOrEmpty(group.Key))
                {
                    continue;
                }

                var itemUris = group
                    .Select(binding => GetValue(binding, "item"))
                    .Where(value => !string.IsNullOrEmpty(value))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();

                if (itemUris.Length != 1)
                {
                    // 同じ IMDb ID を複数の項目が持つ場合はどれが正しいか判断できないため採用しない
                    _logger.LogWarning(
                        "Wikidata で IMDb ID に対応する項目を一意に決められませんでした。imdbId={ImdbId} 候補数={Count}",
                        group.Key, itemUris.Length);
                    continue;
                }

                var qid = itemUris[0].Split('/').LastOrDefault();
                if (string.IsNullOrEmpty(qid))
                {
                    continue;
                }

                var links = new List<ResolvedExternalLink>
                {
                    new(ExternalProvider.Wikidata, qid, $"https://www.wikidata.org/wiki/{qid}")
                };

                AddWikipediaLink(links, group, languages);
                AddIdentifierLink(links, group, "allcinema", ExternalProvider.Allcinema,
                    kind == WikidataTargetKind.Movie
                        ? "https://www.allcinema.net/cinema/{0}"
                        : "https://www.allcinema.net/person/{0}");
                AddIdentifierLink(links, group, "allmovie", ExternalProvider.AllMovie,
                    kind == WikidataTargetKind.Movie
                        ? "https://www.allmovie.com/movie/-{0}"
                        : "https://www.allmovie.com/artist/{0}");
                AddIdentifierLink(links, group, "rottentomatoes", ExternalProvider.RottenTomatoes,
                    "https://www.rottentomatoes.com/{0}");
                AddIdentifierLink(links, group, "metacritic", ExternalProvider.Metacritic,
                    "https://www.metacritic.com/{0}");

                results.Add(new WikidataLookupResult(group.Key, links));
            }

            return results;
        }

        /// <summary>
        /// 優先順位の高い言語から順に Wikipedia 記事を探し、最初に見つかったものを追加します。
        /// </summary>
        private static void AddWikipediaLink(
            List<ResolvedExternalLink> links,
            IEnumerable<Dictionary<string, SparqlValue>> bindings,
            IReadOnlyList<string> languages)
        {
            var rows = bindings.ToArray();

            foreach (var language in languages)
            {
                var articleUrl = rows
                    .Select(binding => GetValue(binding, ArticleVariableName(language)))
                    .FirstOrDefault(value => !string.IsNullOrEmpty(value));

                if (string.IsNullOrEmpty(articleUrl))
                {
                    continue;
                }

                // 記事タイトルは URL の末尾セグメント。表示・検索用にデコードして保持する
                var encodedTitle = articleUrl.Split('/').LastOrDefault() ?? string.Empty;
                var title = Uri.UnescapeDataString(encodedTitle).Replace('_', ' ');

                links.Add(new ResolvedExternalLink(ExternalProvider.Wikipedia, title, articleUrl));
                return;
            }
        }

        /// <summary>
        /// 識別子系のプロパティから URL を組み立てて追加します。値がない場合は何もしません。
        /// </summary>
        private static void AddIdentifierLink(
            List<ResolvedExternalLink> links,
            IEnumerable<Dictionary<string, SparqlValue>> bindings,
            string variableName,
            ExternalProvider provider,
            string urlFormat)
        {
            var identifier = bindings
                .Select(binding => GetValue(binding, variableName))
                .FirstOrDefault(value => !string.IsNullOrEmpty(value) && IsSafeIdentifier(value));

            if (string.IsNullOrEmpty(identifier))
            {
                return;
            }

            links.Add(new ResolvedExternalLink(provider, identifier, string.Format(urlFormat, identifier)));
        }

        /// <summary>
        /// URL のパスへそのまま埋め込める識別子かどうかを判定します。
        /// Rotten Tomatoes や Metacritic の ID は <c>m/xxx</c> のようにスラッシュを含むため、
        /// エンコードせずに連結する代わりにここで文字種を制限する。
        /// </summary>
        private static bool IsSafeIdentifier(string value)
            => !value.Contains("..", StringComparison.Ordinal) && SafeIdentifierPattern().IsMatch(value);

        /// <summary>
        /// 応答行から変数の値を取り出します。未束縛の場合は空文字を返します。
        /// </summary>
        private static string GetValue(Dictionary<string, SparqlValue> binding, string variableName)
            => binding.TryGetValue(variableName, out var value) ? value.Value ?? string.Empty : string.Empty;

        [GeneratedRegex(@"^(tt|nm)\d+$", RegexOptions.CultureInvariant)]
        private static partial Regex ImdbIdPattern();

        [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._~/-]*$", RegexOptions.CultureInvariant)]
        private static partial Regex SafeIdentifierPattern();

        /// <summary>
        /// SPARQL JSON 応答のルート。
        /// </summary>
        private sealed class SparqlResponse
        {
            public SparqlResults? Results { get; set; }
        }

        /// <summary>
        /// SPARQL JSON 応答の結果部。
        /// </summary>
        private sealed class SparqlResults
        {
            public List<Dictionary<string, SparqlValue>>? Bindings { get; set; }
        }

        /// <summary>
        /// SPARQL JSON 応答の 1 変数分の値。
        /// </summary>
        private sealed class SparqlValue
        {
            public string? Value { get; set; }
        }
    }
}
