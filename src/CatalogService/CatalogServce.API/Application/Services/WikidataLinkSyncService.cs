using System.Diagnostics;
using DotNext;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// Wikidata から映画・人物の外部リンク（Wikipedia / allcinema / AllMovie / Rotten Tomatoes / Metacritic）を
    /// 取り込み、<c>ExternalIds</c> に保存するサービス。
    /// レビュースコアと異なり値が変動しないため、対象は Wikidata ID が未解決のものだけに絞る。
    /// 解決できた時点で対象から外れるので、進捗を記録する専用テーブルを持たずに収束する。
    /// </summary>
    public class WikidataLinkSyncService : IWikidataLinkSyncService
    {
        private readonly ILogger<WikidataLinkSyncService> _logger;
        private readonly IExternalLinkRepository _repository;
        private readonly IWikidataSparqlClient _client;
        private readonly IMovieCacheService _movieCache;
        private readonly IPersonCacheService _personCache;
        private readonly IOptions<WikidataLinkOptions> _options;

        public WikidataLinkSyncService(
            ILogger<WikidataLinkSyncService> logger,
            IExternalLinkRepository repository,
            IWikidataSparqlClient client,
            IMovieCacheService movieCache,
            IPersonCacheService personCache,
            IOptions<WikidataLinkOptions> options)
        {
            _logger = logger;
            _repository = repository;
            _client = client;
            _movieCache = movieCache;
            _personCache = personCache;
            _options = options;
        }

        /// <summary>
        /// 未解決の映画・人物について外部リンクを取得し、保存します。
        /// </summary>
        public async Task<Result<WikidataLinkSyncResultDto>> SyncAsync(CancellationToken cancellationToken)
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
                _logger.LogError(ex, "Wikidata 外部リンクの取り込みで想定外のエラーが発生しました。");
                return Result.FromException<WikidataLinkSyncResultDto>(ex);
            }
        }

        private async Task<WikidataLinkSyncResultDto> RunAsync(CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var options = _options.Value;
            var maxTargets = options.NormalizedMaxTargetsPerRun;

            var movieTargets = await _repository
                .GetUnresolvedTargetsAsync(WikidataTargetKind.Movie, maxTargets, cancellationToken)
                .ConfigureAwait(false);
            var personTargets = await _repository
                .GetUnresolvedTargetsAsync(WikidataTargetKind.Person, maxTargets, cancellationToken)
                .ConfigureAwait(false);

            var result = new WikidataLinkSyncResultDto
            {
                TargetCount = movieTargets.Count + personTargets.Count
            };

            if (result.TargetCount == 0)
            {
                stopwatch.Stop();
                result.Elapsed = stopwatch.Elapsed;
                _logger.LogInformation("Wikidata 外部リンクの取り込み対象がないためスキップしました。");
                return result;
            }

            _logger.LogInformation(
                "Wikidata 外部リンクの取り込みを開始します。映画={MovieCount}件 人物={PersonCount}件",
                movieTargets.Count, personTargets.Count);

            await ProcessTargetsAsync(WikidataTargetKind.Movie, movieTargets, result, stopwatch, cancellationToken)
                .ConfigureAwait(false);
            await ProcessTargetsAsync(WikidataTargetKind.Person, personTargets, result, stopwatch, cancellationToken)
                .ConfigureAwait(false);

            stopwatch.Stop();
            result.Elapsed = stopwatch.Elapsed;

            _logger.LogInformation(
                "Wikidata 外部リンクの取り込みが完了しました。対象={TargetCount}件 解決={ResolvedCount}件 保存={SavedLinkCount}件 失敗クエリ={FailedBatchCount}件 所要時間={Elapsed}",
                result.TargetCount, result.ResolvedCount, result.SavedLinkCount, result.FailedBatchCount, result.Elapsed);

            return result;
        }

        /// <summary>
        /// 対象をバッチに分割して問い合わせ、解決できたものを保存します。
        /// </summary>
        private async Task ProcessTargetsAsync(
            WikidataTargetKind kind,
            IReadOnlyList<WikidataLinkTarget> targets,
            WikidataLinkSyncResultDto result,
            Stopwatch stopwatch,
            CancellationToken cancellationToken)
        {
            if (targets.Count == 0)
            {
                return;
            }

            var options = _options.Value;
            var batchSize = options.NormalizedBatchSize;
            var maxRunDuration = options.NormalizedMaxRunDuration;
            var requestDelay = TimeSpan.FromMilliseconds(options.NormalizedRequestDelayMilliseconds);
            var isFirstBatch = true;

            // 同じ IMDb ID を複数の対象が持つ可能性があるため、ID から対象を引ける形にしておく
            var targetsByImdbId = targets.ToLookup(target => target.ImdbId, StringComparer.OrdinalIgnoreCase);

            for (var offset = 0; offset < targets.Count; offset += batchSize)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (stopwatch.Elapsed >= maxRunDuration)
                {
                    _logger.LogInformation(
                        "実行時間の上限（{MaxRunDuration}）に達したため {Kind} の取り込みを打ち切りました。処理済み={ProcessedCount}/{TargetCount}件",
                        maxRunDuration, kind, offset, targets.Count);
                    return;
                }

                // WDQS は直列アクセスが前提のため、クエリの間隔を空ける（2 回目以降）
                if (!isFirstBatch && requestDelay > TimeSpan.Zero)
                {
                    await Task.Delay(requestDelay, cancellationToken).ConfigureAwait(false);
                }

                isFirstBatch = false;

                var batch = targets
                    .Skip(offset)
                    .Take(batchSize)
                    .Select(target => target.ImdbId)
                    .ToArray();

                var lookups = await _client.LookupAsync(kind, batch, cancellationToken).ConfigureAwait(false);

                if (lookups is null)
                {
                    // このバッチは次回の周期で再試行される（解決済みにならないため対象に残る）
                    result.FailedBatchCount++;
                    _logger.LogWarning("Wikidata への問い合わせに失敗しました。kind={Kind} 件数={Count}", kind, batch.Length);
                    continue;
                }

                foreach (var lookup in lookups)
                {
                    foreach (var target in targetsByImdbId[lookup.ImdbId])
                    {
                        await SaveLinksAsync(kind, target, lookup, result, cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }

        /// <summary>
        /// 解決した外部リンクを 1 件分保存します。個々の失敗は全体を中断しません。
        /// </summary>
        private async Task SaveLinksAsync(
            WikidataTargetKind kind,
            WikidataLinkTarget target,
            WikidataLookupResult lookup,
            WikidataLinkSyncResultDto result,
            CancellationToken cancellationToken)
        {
            ExternalLinkUpsertResult upserted;
            try
            {
                upserted = await _repository
                    .UpsertLinksAsync(kind, target.EntityId, lookup.Links, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "外部リンクの保存に失敗しました。kind={Kind} entityId={EntityId} imdbId={ImdbId}",
                    kind, target.EntityId, target.ImdbId);
                return;
            }

            result.ResolvedCount++;
            result.SavedLinkCount += upserted.SavedCount;

            if (upserted.SavedCount == 0)
            {
                return;
            }

            // リンクが増えた対象のみ詳細キャッシュを無効化する。
            // 映画・人物とも詳細 DTO に外部リンクを含むため、両方を対象にする
            if (kind == WikidataTargetKind.Movie)
            {
                await _movieCache.InvalidateAsync(target.EntityId, upserted.ExternalIds).ConfigureAwait(false);
            }
            else
            {
                await _personCache.InvalidateAsync(target.EntityId, upserted.ExternalIds).ConfigureAwait(false);
            }
        }
    }
}
