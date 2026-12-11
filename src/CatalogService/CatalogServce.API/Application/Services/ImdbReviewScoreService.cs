using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// IMDb 公式の評価データセットからレビュースコアを取り込み、<c>MovieReviewScores</c> に保存するサービス。
    /// 取り込みの対象抽出・周期・実行時間制御は TMDB と同一仕様（<see cref="ReviewScoreSyncServiceBase"/>）だが、
    /// 取得は 1 周期につき 1 回のデータセットダウンロードにまとめる。
    /// </summary>
    public class ImdbReviewScoreService : ReviewScoreSyncServiceBase, IImdbReviewScoreService
    {
        private readonly IImdbRatingsDatasetClient _datasetClient;
        private readonly ImdbReviewScoreOptions _options;

        /// <summary>今回の周期で取得したレーティング。PrepareAsync で設定する</summary>
        private IReadOnlyDictionary<string, ReviewScoreFetchResult> _ratings =
            new Dictionary<string, ReviewScoreFetchResult>();

        public ImdbReviewScoreService(
            ILogger<ImdbReviewScoreService> logger,
            IMovieReviewScoreRepository repository,
            IImdbRatingsDatasetClient datasetClient,
            IMovieCacheService cache,
            IOptions<ImdbReviewScoreOptions> options,
            TimeProvider timeProvider)
            : base(logger, repository, cache, timeProvider)
        {
            _datasetClient = datasetClient;
            _options = options.Value;
        }

        /// <inheritdoc />
        protected override ExternalProvider Provider => ExternalProvider.Imdb;

        /// <inheritdoc />
        protected override string ProviderName => "IMDb";

        /// <inheritdoc />
        protected override ReviewScoreOptionsBase Options => _options;

        /// <summary>
        /// 対象の IMDb ID を集めてデータセットを 1 回だけ取得します。
        /// 取得できなかった場合は、既存のスコアを誤って「評価なし」で上書きしないよう周期を中止します。
        /// </summary>
        protected override async Task PrepareAsync(IReadOnlyList<ReviewScoreTarget> targets, CancellationToken cancellationToken)
        {
            // IMDb ID の大文字小文字差を吸収する
            var imdbIds = targets
                .Select(target => target.ExternalId)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var ratings = await _datasetClient.GetRatingsAsync(imdbIds, cancellationToken).ConfigureAwait(false);

            _ratings = ratings ?? throw new InvalidOperationException(
                "IMDb 評価データセットを取得できなかったため、レビュースコアの取り込みを中止しました。");
        }

        /// <summary>
        /// 取得済みのデータセットから該当作品のレーティングを返します。
        /// データセットに含まれない作品は「評価なし」として扱い、次回の取得対象から外します
        /// （title.ratings には評価が 1 件もない作品は収録されないため）。
        /// </summary>
        protected override Task<ReviewScoreFetchResult?> FetchScoreAsync(string externalId, CancellationToken cancellationToken)
        {
            var rating = _ratings.TryGetValue(externalId, out var found)
                ? found
                : new ReviewScoreFetchResult(0m, 0);

            return Task.FromResult<ReviewScoreFetchResult?>(rating);
        }
    }
}
