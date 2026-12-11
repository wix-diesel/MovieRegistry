using System.Diagnostics;
using DotNext;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// TMDB から日本の配信情報を取り込み、<c>MovieWatchProviders</c> に保存するサービス。
    /// 定期取り込み（<see cref="SyncAsync"/>）と登録時取得（<see cref="SyncMovieAsync"/>）が
    /// 同じ保存規則を通るよう、映画 1 件分の処理を共有する。
    /// </summary>
    public class MovieWatchProviderSyncService : IMovieWatchProviderSyncService
    {
        private readonly ILogger<MovieWatchProviderSyncService> _logger;
        private readonly IMovieWatchProviderRepository _repository;
        private readonly IMovieWatchProviderApiClient _apiClient;
        private readonly IMovieCacheService _cache;
        private readonly IOptions<MovieWatchProviderOptions> _options;
        private readonly TimeProvider _timeProvider;

        public MovieWatchProviderSyncService(
            ILogger<MovieWatchProviderSyncService> logger,
            IMovieWatchProviderRepository repository,
            IMovieWatchProviderApiClient apiClient,
            IMovieCacheService cache,
            IOptions<MovieWatchProviderOptions> options,
            TimeProvider timeProvider)
        {
            _logger = logger;
            _repository = repository;
            _apiClient = apiClient;
            _cache = cache;
            _options = options;
            _timeProvider = timeProvider;
        }

        /// <inheritdoc />
        public async Task<Result<WatchProviderSyncResultDto>> SyncAsync(CancellationToken cancellationToken)
        {
            try
            {
                return Result.FromValue(await RunAsync(cancellationToken).ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "配信情報の取り込みで想定外のエラーが発生しました。");
                return Result.FromException<WatchProviderSyncResultDto>(ex);
            }
        }

        /// <inheritdoc />
        public async Task<Result<bool>> SyncMovieAsync(long movieId, CancellationToken cancellationToken)
        {
            try
            {
                var target = await _repository.GetTargetAsync(movieId, cancellationToken).ConfigureAwait(false);
                if (target is null)
                {
                    // TMDB の外部 ID を持たない映画は取り込み対象外
                    _logger.LogDebug("TMDB の外部 ID がないため配信情報を取得しません。movieId={MovieId}", movieId);
                    return Result.FromValue(false);
                }

                var result = new WatchProviderSyncResultDto { TargetCount = 1 };
                await ProcessTargetAsync(target, result, cancellationToken).ConfigureAwait(false);
                return Result.FromValue(result.UpdatedCount > 0);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "配信情報の取り込みで想定外のエラーが発生しました。movieId={MovieId}", movieId);
                return Result.FromException<bool>(ex);
            }
        }

        private async Task<WatchProviderSyncResultDto> RunAsync(CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var options = _options.Value;
            var maxRunDuration = options.NormalizedMaxRunDuration;
            var requestDelay = TimeSpan.FromMilliseconds(options.NormalizedRequestDelayMilliseconds);
            var threshold = _timeProvider.GetUtcNow().UtcDateTime - options.NormalizedPollingInterval;

            var targets = await _repository
                .GetStaleTargetsAsync(threshold, options.NormalizedMaxMoviesPerRun, cancellationToken)
                .ConfigureAwait(false);

            var result = new WatchProviderSyncResultDto { TargetCount = targets.Count };

            if (targets.Count == 0)
            {
                stopwatch.Stop();
                result.Elapsed = stopwatch.Elapsed;
                _logger.LogInformation("配信情報の取り込み対象がないためスキップしました。");
                return result;
            }

            _logger.LogInformation("配信情報の取り込みを開始します。対象={TargetCount}件", targets.Count);

            var processedCount = 0;
            foreach (var target in targets)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (stopwatch.Elapsed >= maxRunDuration)
                {
                    _logger.LogInformation(
                        "実行時間の上限（{MaxRunDuration}）に達したため配信情報の取り込みを打ち切りました。処理済み={ProcessedCount}/{TargetCount}件",
                        maxRunDuration, processedCount, targets.Count);
                    break;
                }

                // 各リクエストの間隔を空ける（2 件目以降）
                if (processedCount > 0 && requestDelay > TimeSpan.Zero)
                {
                    await Task.Delay(requestDelay, cancellationToken).ConfigureAwait(false);
                }

                processedCount++;
                await ProcessTargetAsync(target, result, cancellationToken).ConfigureAwait(false);
            }

            stopwatch.Stop();
            result.Elapsed = stopwatch.Elapsed;

            _logger.LogInformation(
                "配信情報の取り込みが完了しました。成功={SuccessCount}件 失敗={FailureCount}件 更新={UpdatedCount}件 所要時間={Elapsed}",
                result.SuccessCount, result.FailureCount, result.UpdatedCount, result.Elapsed);

            return result;
        }

        /// <summary>
        /// 映画 1 件分の配信情報を取得して保存します。個々の失敗は全体を中断しません。
        /// </summary>
        private async Task ProcessTargetAsync(WatchProviderTarget target, WatchProviderSyncResultDto result, CancellationToken cancellationToken)
        {
            WatchProviderFetchResult? fetched;
            try
            {
                fetched = await _apiClient.GetWatchProvidersAsync(target.ExternalId, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (ReviewScoreAuthenticationException)
            {
                // API キー不正は継続しても全件失敗するため、周期全体を中止する
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "TMDB からの配信情報の取得に失敗しました。movieId={MovieId} externalId={ExternalId}",
                    target.MovieId, target.ExternalId);
                await MarkAttemptedAsync(target, result, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (fetched is null)
            {
                // 取得失敗。既存の配信情報と FetchedAt を保持し、AttemptedAt のみ更新する
                await MarkAttemptedAsync(target, result, cancellationToken).ConfigureAwait(false);
                return;
            }

            var offers = NormalizeOffers(fetched.Offers, target);
            var watchPageUrl = NormalizeWatchPageUrl(fetched.WatchPageUrl, target);
            var fetchedAt = _timeProvider.GetUtcNow().UtcDateTime;

            bool changed;
            try
            {
                changed = await _repository
                    .ReplaceAsync(target.MovieId, offers, watchPageUrl, fetchedAt, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (DbUpdateException ex)
            {
                // 複数インスタンスが同じ映画を同時に処理した場合。他の映画の取り込みは止めない
                _logger.LogWarning(ex, "配信情報の保存が競合したためスキップしました。movieId={MovieId}", target.MovieId);
                result.FailureCount++;
                return;
            }

            result.SuccessCount++;

            if (!changed)
            {
                return;
            }

            result.UpdatedCount++;

            // 内容が変化した映画のみ詳細キャッシュを無効化する
            var externalIds = new List<ExternalServiceId>
            {
                new() { MovieId = target.MovieId, Provider = ExternalProvider.Tmdb, ExternalId = target.ExternalId }
            };
            await _cache.InvalidateAsync(target.MovieId, externalIds).ConfigureAwait(false);
        }

        /// <summary>
        /// 取得できなかった映画について、最終試行日時のみを更新します。
        /// </summary>
        private async Task MarkAttemptedAsync(WatchProviderTarget target, WatchProviderSyncResultDto result, CancellationToken cancellationToken)
        {
            result.FailureCount++;
            var attemptedAt = _timeProvider.GetUtcNow().UtcDateTime;
            await _repository.MarkAttemptedAsync(target.MovieId, attemptedAt, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// 外部データを保存できる形へ整えます。名称・提供形態が空の要素と主キーの重複を除外します。
        /// </summary>
        private List<WatchProviderOffer> NormalizeOffers(IReadOnlyList<WatchProviderOffer> offers, WatchProviderTarget target)
        {
            var normalized = new List<WatchProviderOffer>(offers.Count);
            var seen = new HashSet<(string OfferType, int TmdbProviderId)>();

            foreach (var offer in offers)
            {
                if (string.IsNullOrWhiteSpace(offer.OfferType) || string.IsNullOrWhiteSpace(offer.ProviderName))
                {
                    _logger.LogWarning(
                        "配信サービスの必須項目が空のためスキップしました。movieId={MovieId} offerType={OfferType} providerId={ProviderId}",
                        target.MovieId, offer.OfferType, offer.TmdbProviderId);
                    continue;
                }

                if (!seen.Add((offer.OfferType, offer.TmdbProviderId)))
                {
                    // 応答内で重複した場合は先頭のみ採用する（主キーの重複を防ぐ）
                    continue;
                }

                normalized.Add(offer);
            }

            return normalized;
        }

        /// <summary>
        /// 視聴ページ URL を検証します。http / https 以外のスキームは保存しません。
        /// </summary>
        private string? NormalizeWatchPageUrl(string? watchPageUrl, WatchProviderTarget target)
        {
            if (string.IsNullOrWhiteSpace(watchPageUrl))
            {
                return null;
            }

            var trimmed = watchPageUrl.Trim();
            if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                return trimmed;
            }

            _logger.LogWarning("視聴ページ URL のスキームが不正なため保存しません。movieId={MovieId} url={Url}",
                target.MovieId, watchPageUrl);
            return null;
        }
    }
}
