using System.Net.Http.Json;
using MovieRegistry.Catalog.API.Infrastructures.ExternalApis;

namespace MovieRegistry.Catalog.API.Infrastructures.ReviewScores
{
    /// <summary>
    /// レビュースコア取得クライアントの共通実装。
    /// 再試行・レート制限・認証エラーの扱いは <see cref="ExternalApiClientBase"/> に委ね、
    /// ここでは GET 専用の呼び出し口だけを提供する。
    /// </summary>
    public abstract class ReviewScoreApiClientBase : ExternalApiClientBase
    {
        protected ReviewScoreApiClientBase(HttpClient httpClient, ILogger logger)
            : base(httpClient, logger)
        {
        }

        /// <summary>
        /// 再試行付きで GET し、成功時に JSON を <typeparamref name="T"/> へ変換して返します。
        /// 取得できない場合（404・再試行上限到達など）は null を返します。
        /// </summary>
        /// <typeparam name="T">応答本文の型</typeparam>
        /// <param name="requestUri">リクエスト URI（相対パスの先頭にスラッシュを付けないこと）</param>
        /// <param name="targetLabel">ログ出力用の対象識別子</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        protected Task<T?> GetJsonWithRetryAsync<T>(string requestUri, string targetLabel, CancellationToken cancellationToken)
            where T : class
            => GetWithRetryAsync<T>(
                requestUri,
                targetLabel,
                (response, token) => response.Content.ReadFromJsonAsync<T>(token),
                cancellationToken);

        /// <summary>
        /// 再試行付きで GET し、成功時に <paramref name="readAsync"/> で本文を読み取ります。
        /// 本文の読み取り中に発生した通信エラーも再試行の対象です。
        /// 取得できない場合（404・再試行上限到達など）は null を返します。
        /// </summary>
        /// <typeparam name="T">読み取り結果の型</typeparam>
        /// <param name="requestUri">リクエスト URI（相対パスの先頭にスラッシュを付けないこと）</param>
        /// <param name="targetLabel">ログ出力用の対象識別子</param>
        /// <param name="readAsync">応答本文の読み取り処理</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        protected Task<T?> GetWithRetryAsync<T>(
            string requestUri,
            string targetLabel,
            Func<HttpResponseMessage, CancellationToken, Task<T?>> readAsync,
            CancellationToken cancellationToken)
            where T : class
            => SendWithRetryAsync(
                () => new HttpRequestMessage(HttpMethod.Get, requestUri),
                targetLabel,
                readAsync,
                cancellationToken);
    }
}
