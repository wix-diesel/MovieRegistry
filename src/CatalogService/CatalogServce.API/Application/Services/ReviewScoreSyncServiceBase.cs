using System.Diagnostics;
using DotNext;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// 外部サービスからレビュースコアを取り込み、<c>MovieReviewScores</c> に保存する処理の共通実装。
    /// 対象抽出・実行時間の制御・保存・キャッシュ無効化は提供元によらず同一で、
    /// 提供元ごとに異なるのは取得元 API の呼び出しのみ。
    /// </summary>
    public abstract class ReviewScoreSyncServiceBase : IReviewScoreSyncService
    {
        private readonly ILogger _logger;
        private readonly IMovieReviewScoreRepository _repository;
        private readonly IMovieCacheService _cache;
        private readonly TimeProvider _timeProvider;

        protected ReviewScoreSyncServiceBase(
            ILogger logger,
            IMovieReviewScoreRepository repository,
            IMovieCacheService cache,
            TimeProvider timeProvider)
        {
            _logger = logger;
            _repository = repository;
            _cache = cache;
            _timeProvider = timeProvider;
        }

        /// <summary>
        /// 取り込み対象の提供元。
        /// </summary>
        protected abstract ExternalProvider Provider { get; }

        /// <summary>
        /// ログに出力する提供元の表示名（例: TMDB、IMDb）。
        /// </summary>
        protected abstract string ProviderName { get; }

        /// <summary>
        /// 取り込み設定。
        /// </summary>
        protected abstract ReviewScoreOptionsBase Options { get; }

        /// <summary>
        /// 取り込み対象が確定した後、1 件ずつの取得に入る前に 1 回だけ呼ばれます。
        /// データセットを一括取得する提供元がその準備を行うためのフックで、既定では何もしません。
        /// 準備に失敗して取り込みを継続できない場合は例外をスローしてください。
        /// </summary>
        /// <param name="targets">今回の取り込み対象</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        protected virtual Task PrepareAsync(IReadOnlyList<ReviewScoreTarget> targets, CancellationToken cancellationToken)
            => Task.CompletedTask;

        /// <summary>
        /// 外部サービスからスコアを 1 件取得します。取得できない場合は null を返します。
        /// 認証エラーは <see cref="ReviewScoreAuthenticationException"/> をスローしてください。
        /// </summary>
        /// <param name="externalId">対象提供元における作品 ID</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        protected abstract Task<ReviewScoreFetchResult?> FetchScoreAsync(string externalId, CancellationToken cancellationToken);

        /// <summary>
        /// 取り込み対象の映画についてスコアを取得し、保存します。
        /// </summary>
        public async Task<Result<ReviewScoreSyncResultDto>> SyncAsync(CancellationToken cancellationToken)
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
                _logger.LogError(ex, "{ProviderName} レビュースコアの取り込みで想定外のエラーが発生しました。", ProviderName);
                return Result.FromException<ReviewScoreSyncResultDto>(ex);
            }
        }

        private async Task<ReviewScoreSyncResultDto> RunAsync(CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var options = Options;
            var maxRunDuration = options.NormalizedMaxRunDuration;
            var requestDelay = TimeSpan.FromMilliseconds(options.NormalizedRequestDelayMilliseconds);
            var threshold = _timeProvider.GetUtcNow().UtcDateTime - options.NormalizedPollingInterval;

            var targets = await _repository
                .GetStaleTargetsAsync(Provider, threshold, options.NormalizedMaxMoviesPerRun, cancellationToken)
                .ConfigureAwait(false);

            var result = new ReviewScoreSyncResultDto
            {
                Provider = Provider,
                TargetCount = targets.Count
            };

            if (targets.Count == 0)
            {
                stopwatch.Stop();
                result.Elapsed = stopwatch.Elapsed;
                _logger.LogInformation("{ProviderName} レビュースコアの取り込み対象がないためスキップしました。", ProviderName);
                return result;
            }

            _logger.LogInformation("{ProviderName} レビュースコアの取り込みを開始します。対象={TargetCount}件", ProviderName, targets.Count);

            // 一括取得を行う提供元の準備。失敗した場合は例外で周期を中止する
            await PrepareAsync(targets, cancellationToken).ConfigureAwait(false);

            // 実行時間の上限は 1 件ずつの処理に対して課す。準備（データセットのダウンロード等）に
            // 時間がかかった場合でも、取得済みのデータを 1 件も反映できないまま終わらないようにする。
            // 準備自体の所要時間は、各クライアントが 1 試行ごとに設けるタイムアウトで抑える。
            var processingStopwatch = Stopwatch.StartNew();

            var processedCount = 0;
            foreach (var target in targets)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (processingStopwatch.Elapsed >= maxRunDuration)
                {
                    _logger.LogInformation(
                        "実行時間の上限（{MaxRunDuration}）に達したため {ProviderName} の取り込みを打ち切りました。処理済み={ProcessedCount}/{TargetCount}件",
                        maxRunDuration, ProviderName, processedCount, targets.Count);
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
                "{ProviderName} レビュースコアの取り込みが完了しました。成功={SuccessCount}件 失敗={FailureCount}件 更新={UpdatedCount}件 所要時間={Elapsed}",
                ProviderName, result.SuccessCount, result.FailureCount, result.UpdatedCount, result.Elapsed);

            return result;
        }

        /// <summary>
        /// 映画 1 件分のスコアを取得して保存します。個々の失敗は全体を中断しません。
        /// </summary>
        private async Task ProcessTargetAsync(ReviewScoreTarget target, ReviewScoreSyncResultDto result, CancellationToken cancellationToken)
        {
            ReviewScoreFetchResult? fetched;
            try
            {
                fetched = await FetchScoreAsync(target.ExternalId, cancellationToken).ConfigureAwait(false);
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
                _logger.LogWarning(ex, "{ProviderName} からのスコア取得に失敗しました。movieId={MovieId} externalId={ExternalId}",
                    ProviderName, target.MovieId, target.ExternalId);
                result.FailureCount++;
                return;
            }

            if (fetched is null)
            {
                // 取得できなかった映画は既存値を保持し、FetchedAt も更新しない（次回対象に残す）
                result.FailureCount++;
                return;
            }

            if (fetched.Score < 0m || fetched.Score > 10m || fetched.VoteCount < 0)
            {
                _logger.LogWarning(
                    "{ProviderName} から範囲外の値を受信したため保存をスキップしました。movieId={MovieId} externalId={ExternalId} score={Score} voteCount={VoteCount}",
                    ProviderName, target.MovieId, target.ExternalId, fetched.Score, fetched.VoteCount);
                result.FailureCount++;
                return;
            }

            var fetchedAt = _timeProvider.GetUtcNow().UtcDateTime;
            var changed = await _repository
                .UpsertAsync(target.MovieId, Provider, fetched.Score, fetched.VoteCount, fetchedAt, cancellationToken)
                .ConfigureAwait(false);

            result.SuccessCount++;

            if (!changed)
            {
                return;
            }

            result.UpdatedCount++;

            // 値が変化した映画のみ詳細キャッシュを無効化する
            var externalIds = new List<ExternalServiceId>
            {
                new() { MovieId = target.MovieId, Provider = Provider, ExternalId = target.ExternalId }
            };
            await _cache.InvalidateAsync(target.MovieId, externalIds).ConfigureAwait(false);
        }
    }
}
