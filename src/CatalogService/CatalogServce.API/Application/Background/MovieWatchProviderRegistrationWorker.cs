using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;

namespace MovieRegistry.Catalog.API.Application.Background
{
    /// <summary>
    /// 登録時取得キューを消費し、新規登録された映画の配信情報を 1 件ずつ取得するワーカー。
    /// 一括インポート時も単一のコンシューマが直列に処理し、定期取り込みと同じ間隔を挟むことで
    /// TMDB のレート制限を守る。
    /// </summary>
    public class MovieWatchProviderRegistrationWorker : BackgroundService
    {
        private readonly ILogger<MovieWatchProviderRegistrationWorker> _logger;
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IMovieWatchProviderQueue _queue;
        private readonly IOptions<MovieWatchProviderOptions> _options;

        public MovieWatchProviderRegistrationWorker(
            ILogger<MovieWatchProviderRegistrationWorker> logger,
            IServiceScopeFactory scopeFactory,
            IMovieWatchProviderQueue queue,
            IOptions<MovieWatchProviderOptions> options)
        {
            _logger = logger;
            _scopeFactory = scopeFactory;
            _queue = queue;
            _options = options;
        }

        /// <summary>
        /// キューに投入された映画 ID を順に処理します。
        /// </summary>
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            if (!_options.Value.RegistrationEnabled)
            {
                _logger.LogWarning("設定により、登録時の配信情報取得を開始しません。");
                return;
            }

            // 起動完了をブロックしないよう、ホストの起動処理から切り離して実行する
            await Task.Yield();

            var requestDelay = TimeSpan.FromMilliseconds(_options.Value.NormalizedRequestDelayMilliseconds);

            while (!stoppingToken.IsCancellationRequested)
            {
                long movieId;
                try
                {
                    movieId = await _queue.DequeueAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // アプリ停止時の正常な終了
                    return;
                }

                await ProcessAsync(movieId, stoppingToken).ConfigureAwait(false);

                if (requestDelay > TimeSpan.Zero)
                {
                    try
                    {
                        await Task.Delay(requestDelay, stoppingToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }
            }
        }

        /// <summary>
        /// 映画 1 件分の配信情報を取得します。認証エラーを含む例外もワーカーを止めません。
        /// </summary>
        private async Task ProcessAsync(long movieId, CancellationToken stoppingToken)
        {
            try
            {
                // リクエストスコープを持ち出さないよう、コンシューマ側でスコープを作る
                using var scope = _scopeFactory.CreateScope();
                var service = scope.ServiceProvider.GetRequiredService<IMovieWatchProviderSyncService>();
                var result = await service.SyncMovieAsync(movieId, stoppingToken).ConfigureAwait(false);

                if (!result.IsSuccessful)
                {
                    _logger.LogWarning(result.Error, "登録時の配信情報取得に失敗しました。movieId={MovieId}", movieId);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // アプリ停止時の正常な終了
            }
            catch (Exception ex)
            {
                // 1 件の失敗で以後の登録時取得が止まらないよう、ログに留めて次の映画へ進む
                _logger.LogWarning(ex, "登録時の配信情報取得で想定外のエラーが発生しました。movieId={MovieId}", movieId);
            }
        }
    }
}
