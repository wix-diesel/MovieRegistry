using System.Net;

namespace MovieRegistry.Catalog.API.Infrastructures.ExternalApis
{
    /// <summary>
    /// 外部サービスへ HTTP リクエストを送るクライアントの共通実装。
    /// 再試行・レート制限・認証エラーの扱いは提供元によらず同一のため、ここに集約する。
    /// GET 専用の呼び出しは <see cref="ReviewScores.ReviewScoreApiClientBase"/> が薄く包む。
    /// </summary>
    public abstract class ExternalApiClientBase
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger _logger;

        protected ExternalApiClientBase(HttpClient httpClient, ILogger logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        /// <summary>
        /// ログに出力する提供元の表示名（例: TMDB、IMDb、Wikidata）。
        /// </summary>
        protected abstract string ProviderName { get; }

        /// <summary>
        /// 最大再試行回数。設定値から取得する。
        /// </summary>
        protected abstract int MaxRetryCount { get; }

        /// <summary>
        /// 1 回の試行（送信から本文の読み取り完了まで）に許容する時間。
        /// <see cref="HttpCompletionOption.ResponseHeadersRead"/> では <see cref="HttpClient.Timeout"/> が
        /// ヘッダー受信までしか効かず、本文の途中でサーバーが停止すると読み取りが解除されないため、
        /// 本文の読み取りを含めた上限をここで設ける。
        /// </summary>
        protected abstract TimeSpan RequestTimeout { get; }

        /// <summary>
        /// 認証エラー時にスローする例外を生成します。認証を必要としない提供元は null を返してください
        /// （null の場合は取得失敗として扱います）。
        /// </summary>
        /// <param name="statusCode">受信した HTTP ステータスコード</param>
        protected abstract Exception? CreateAuthenticationException(HttpStatusCode statusCode);

        /// <summary>
        /// ベース URL の末尾スラッシュを補います。付けないと相対パス結合時に末尾セグメントが失われます。
        /// </summary>
        /// <param name="baseUrl">設定値のベース URL</param>
        /// <param name="fallbackUrl">未設定時に使用する既定の URL</param>
        protected void EnsureBaseAddress(string? baseUrl, string fallbackUrl)
        {
            if (_httpClient.BaseAddress is not null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                baseUrl = fallbackUrl;
            }

            _httpClient.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
        }

        /// <summary>
        /// 再試行付きでリクエストを送信し、成功時に <paramref name="readAsync"/> で本文を読み取ります。
        /// 本文の読み取り中に発生した通信エラーも再試行の対象です。
        /// 取得できない場合（404・再試行上限到達など）は null を返します。
        /// </summary>
        /// <typeparam name="T">読み取り結果の型</typeparam>
        /// <param name="requestFactory">リクエストを生成するデリゲート。再試行のたびに呼び出されます
        /// （<see cref="HttpRequestMessage"/> は再送できないため、毎回新しいインスタンスが必要）</param>
        /// <param name="targetLabel">ログ出力用の対象識別子</param>
        /// <param name="readAsync">応答本文の読み取り処理</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        protected async Task<T?> SendWithRetryAsync<T>(
            Func<HttpRequestMessage> requestFactory,
            string targetLabel,
            Func<HttpResponseMessage, CancellationToken, Task<T?>> readAsync,
            CancellationToken cancellationToken)
            where T : class
        {
            var maxRetryCount = MaxRetryCount;

            for (var attempt = 0; ; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                TimeSpan? retryAfter;
                try
                {
                    // 本文の読み取りを含めて 1 試行の時間を制限する。
                    // ResponseHeadersRead では HttpClient.Timeout が本文の読み取りに効かないため、
                    // これがないとサーバーが本文送信を止めた際に解除されずブロックし続ける
                    using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    attemptCts.CancelAfter(RequestTimeout);
                    var attemptToken = attemptCts.Token;

                    using var request = requestFactory();

                    // 大きな応答をストリームで読めるよう、ヘッダー受信時点で制御を返す
                    using var response = await _httpClient
                        .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, attemptToken)
                        .ConfigureAwait(false);

                    if (response.IsSuccessStatusCode)
                    {
                        return await readAsync(response, attemptToken).ConfigureAwait(false);
                    }

                    switch (response.StatusCode)
                    {
                        case HttpStatusCode.NotFound:
                            // 提供元に対象が存在しない。再試行しても変わらないためスキップする
                            _logger.LogInformation("{ProviderName} に対象が存在しません。target={Target}", ProviderName, targetLabel);
                            return null;

                        case HttpStatusCode.Unauthorized:
                        case HttpStatusCode.Forbidden:
                            // API キー不正。継続しても全件失敗するため周期を中止させる
                            var authenticationException = CreateAuthenticationException(response.StatusCode);
                            if (authenticationException is not null)
                            {
                                throw authenticationException;
                            }

                            _logger.LogWarning("{ProviderName} へのアクセスが拒否されました。target={Target} statusCode={StatusCode}",
                                ProviderName, targetLabel, (int)response.StatusCode);
                            return null;

                        case HttpStatusCode.TooManyRequests:
                            if (attempt >= maxRetryCount)
                            {
                                _logger.LogWarning("{ProviderName} のレート制限により取得できませんでした（再試行上限に到達）。target={Target}",
                                    ProviderName, targetLabel);
                                return null;
                            }
                            retryAfter = response.Headers.RetryAfter?.Delta;
                            break;

                        default:
                            if ((int)response.StatusCode >= 500 && attempt < maxRetryCount)
                            {
                                retryAfter = null;
                                break;
                            }

                            _logger.LogWarning("{ProviderName} からの応答が異常です。target={Target} statusCode={StatusCode}",
                                ProviderName, targetLabel, (int)response.StatusCode);
                            return null;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // 呼び出し元によるキャンセル（アプリ停止など）は再試行せず伝播させる
                    throw;
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException or OperationCanceledException)
                {
                    // ネットワーク断・応答なし・1 試行のタイムアウトは再試行対象。
                    // 本文の読み取り途中で切れた場合やサーバーが送信を止めた場合もここに入る
                    if (attempt >= maxRetryCount)
                    {
                        _logger.LogWarning(ex, "{ProviderName} へのリクエストが失敗しました（再試行上限に到達）。target={Target}",
                            ProviderName, targetLabel);
                        return null;
                    }

                    await DelayForRetryAsync(attempt, null, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                await DelayForRetryAsync(attempt, retryAfter, cancellationToken).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// 再試行前の待機を行います。Retry-After が指定されている場合はそれを優先します。
        /// </summary>
        private static Task DelayForRetryAsync(int attempt, TimeSpan? retryAfter, CancellationToken cancellationToken)
        {
            // 指数バックオフ（1 秒, 2 秒, 4 秒 ...）
            var delay = retryAfter ?? TimeSpan.FromSeconds(Math.Pow(2, attempt));
            return Task.Delay(delay, cancellationToken);
        }
    }
}
