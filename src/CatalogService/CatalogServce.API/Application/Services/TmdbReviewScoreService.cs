using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// TMDB からレビュースコアを取り込み、<c>MovieReviewScores</c> に保存するサービス。
    /// </summary>
    public class TmdbReviewScoreService : ReviewScoreSyncServiceBase, ITmdbReviewScoreService
    {
        private readonly ITmdbReviewScoreApiClient _apiClient;
        private readonly TmdbReviewScoreOptions _options;

        public TmdbReviewScoreService(
            ILogger<TmdbReviewScoreService> logger,
            IMovieReviewScoreRepository repository,
            ITmdbReviewScoreApiClient apiClient,
            IMovieCacheService cache,
            IOptions<TmdbReviewScoreOptions> options,
            TimeProvider timeProvider)
            : base(logger, repository, cache, timeProvider)
        {
            _apiClient = apiClient;
            _options = options.Value;
        }

        /// <inheritdoc />
        protected override ExternalProvider Provider => ExternalProvider.Tmdb;

        /// <inheritdoc />
        protected override string ProviderName => "TMDB";

        /// <inheritdoc />
        protected override ReviewScoreOptionsBase Options => _options;

        /// <inheritdoc />
        protected override async Task<ReviewScoreFetchResult?> FetchScoreAsync(string externalId, CancellationToken cancellationToken)
        {
            var response = await _apiClient.GetReviewScoreAsync(externalId, cancellationToken).ConfigureAwait(false);
            return response is null ? null : new ReviewScoreFetchResult(response.VoteAverage, response.VoteCount);
        }
    }
}
