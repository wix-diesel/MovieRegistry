using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Infrastructures.ReviewScores;

namespace MovieRegistry.Catalog.API.Infrastructures.Imdb
{
    /// <summary>
    /// IMDb 公式の評価データセット（title.ratings.tsv.gz）を取得するクライアント。
    /// ファイルは数百万行あるため全体を保持せず、ダウンロードしながら必要な IMDb ID の行だけを抜き出す。
    /// </summary>
    public class ImdbRatingsDatasetClient : ReviewScoreApiClientBase, IImdbRatingsDatasetClient
    {
        private const string DefaultDatasetUrl = "https://datasets.imdbws.com/title.ratings.tsv.gz";

        private readonly ILogger<ImdbRatingsDatasetClient> _logger;
        private readonly IOptions<ImdbReviewScoreOptions> _options;
        private readonly string _datasetUrl;

        public ImdbRatingsDatasetClient(
            HttpClient httpClient,
            IConfiguration configuration,
            IOptions<ImdbReviewScoreOptions> options,
            ILogger<ImdbRatingsDatasetClient> logger)
            : base(httpClient, logger)
        {
            _logger = logger;
            _options = options;

            var datasetUrl = configuration["Imdb:DatasetUrl"];
            _datasetUrl = string.IsNullOrWhiteSpace(datasetUrl) ? DefaultDatasetUrl : datasetUrl;
        }

        /// <inheritdoc />
        protected override string ProviderName => "IMDb";

        /// <inheritdoc />
        protected override int MaxRetryCount => _options.Value.NormalizedMaxRetryCount;

        /// <inheritdoc />
        protected override TimeSpan RequestTimeout => _options.Value.NormalizedDatasetTimeout;

        /// <summary>
        /// データセットは認証不要の公開ファイルのため、認証エラーとして扱う応答はありません。
        /// </summary>
        protected override Exception? CreateAuthenticationException(HttpStatusCode statusCode) => null;

        /// <inheritdoc />
        public async Task<IReadOnlyDictionary<string, ReviewScoreFetchResult>?> GetRatingsAsync(
            IReadOnlySet<string> imdbIds,
            CancellationToken cancellationToken)
        {
            if (imdbIds.Count == 0)
            {
                return new Dictionary<string, ReviewScoreFetchResult>();
            }

            var stopwatch = Stopwatch.StartNew();
            _logger.LogInformation("IMDb 評価データセットの取得を開始します。url={DatasetUrl} 対象={TargetCount}件",
                _datasetUrl, imdbIds.Count);

            var ratings = await GetWithRetryAsync(
                _datasetUrl,
                "title.ratings",
                (response, token) => ReadRatingsAsync(response, imdbIds, token),
                cancellationToken).ConfigureAwait(false);

            stopwatch.Stop();

            if (ratings is null)
            {
                _logger.LogWarning("IMDb 評価データセットを取得できませんでした。今回の取り込みは行いません。");
                return null;
            }

            _logger.LogInformation(
                "IMDb 評価データセットの取得が完了しました。対象={TargetCount}件 うち評価あり={FoundCount}件 所要時間={Elapsed}",
                imdbIds.Count, ratings.Count, stopwatch.Elapsed);

            return ratings;
        }

        /// <summary>
        /// gzip 圧縮された TSV を展開しながら 1 行ずつ読み、対象の IMDb ID の行だけを取り出します。
        /// </summary>
        private async Task<Dictionary<string, ReviewScoreFetchResult>?> ReadRatingsAsync(
            HttpResponseMessage response,
            IReadOnlySet<string> imdbIds,
            CancellationToken cancellationToken)
        {
            var result = new Dictionary<string, ReviewScoreFetchResult>(imdbIds.Count, StringComparer.OrdinalIgnoreCase);

            await using var contentStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            await using var gzipStream = new GZipStream(contentStream, CompressionMode.Decompress);
            using var reader = new StreamReader(gzipStream);

            // 1 行目はヘッダー（tconst / averageRating / numVotes）
            await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);

            var invalidLineCount = 0;
            while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
            {
                cancellationToken.ThrowIfCancellationRequested();

                switch (ParseLine(line, imdbIds, out var imdbId, out var rating))
                {
                    case LineParseResult.Parsed:
                        result[imdbId!] = rating!;
                        break;

                    case LineParseResult.Invalid:
                        invalidLineCount++;
                        break;
                }

                // 対象がすべて見つかったら以降の行は読まない
                if (result.Count == imdbIds.Count)
                {
                    break;
                }
            }

            if (invalidLineCount > 0)
            {
                _logger.LogWarning("IMDb 評価データセットに解釈できない行が {InvalidLineCount} 件ありました。該当行は無視します。", invalidLineCount);
            }

            return result;
        }

        /// <summary>データセット 1 行分の解釈結果</summary>
        private enum LineParseResult
        {
            /// <summary>取り込み対象外の作品（データセットの大半がこれに該当する）</summary>
            NotTarget,

            /// <summary>対象の作品として解釈できた</summary>
            Parsed,

            /// <summary>形式が不正で解釈できなかった</summary>
            Invalid
        }

        /// <summary>
        /// データセットの 1 行（tconst / averageRating / numVotes をタブ区切り）を解釈します。
        /// </summary>
        private static LineParseResult ParseLine(
            string line,
            IReadOnlySet<string> imdbIds,
            out string? imdbId,
            out ReviewScoreFetchResult? rating)
        {
            imdbId = null;
            rating = null;

            if (line.Length == 0)
            {
                return LineParseResult.NotTarget;
            }

            var firstTab = line.IndexOf('\t');
            if (firstTab <= 0)
            {
                return LineParseResult.Invalid;
            }

            // ID の照合を先に行い、対象外の行では数値変換を行わない（全行の大半は対象外のため）
            var tconst = line[..firstTab];
            if (!imdbIds.Contains(tconst))
            {
                return LineParseResult.NotTarget;
            }

            var secondTab = line.IndexOf('\t', firstTab + 1);
            if (secondTab < 0)
            {
                return LineParseResult.Invalid;
            }

            var ratingSpan = line.AsSpan(firstTab + 1, secondTab - firstTab - 1);
            var votesSpan = line.AsSpan(secondTab + 1);

            if (!decimal.TryParse(ratingSpan, NumberStyles.Number, CultureInfo.InvariantCulture, out var averageRating)
                || !int.TryParse(votesSpan, NumberStyles.Number, CultureInfo.InvariantCulture, out var numVotes))
            {
                return LineParseResult.Invalid;
            }

            imdbId = tconst;
            rating = new ReviewScoreFetchResult(averageRating, numVotes);
            return LineParseResult.Parsed;
        }
    }
}
