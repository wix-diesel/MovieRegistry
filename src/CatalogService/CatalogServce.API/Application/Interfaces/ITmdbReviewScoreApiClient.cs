using System.Text.Json.Serialization;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// TMDB から取得したレビュースコアの応答。使用するのは平均評価と投票数のみ。
    /// </summary>
    public class TmdbReviewScoreResponse
    {
        /// <summary>
        /// 平均評価（0.0〜10.0）
        /// </summary>
        [JsonPropertyName("vote_average")]
        public decimal VoteAverage { get; set; }

        /// <summary>
        /// 投票数
        /// </summary>
        [JsonPropertyName("vote_count")]
        public int VoteCount { get; set; }
    }

    /// <summary>
    /// TMDB からレビュースコアを取得するクライアント。
    /// </summary>
    public interface ITmdbReviewScoreApiClient
    {
        /// <summary>
        /// 指定した TMDB ID の作品のレビュースコアを取得します。
        /// 取得できない場合（404・再試行上限到達など）は null を返します。
        /// 認証エラー（401 / 403）の場合は <see cref="TmdbAuthenticationException"/> をスローします。
        /// </summary>
        /// <param name="tmdbId">TMDB の作品 ID</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task<TmdbReviewScoreResponse?> GetReviewScoreAsync(string tmdbId, CancellationToken cancellationToken);
    }

    /// <summary>
    /// TMDB の認証に失敗したことを示す例外。API キーが不正な場合は継続しても全件失敗するため、
    /// 呼び出し元は当該周期の取り込みを中止する。
    /// </summary>
    public class TmdbAuthenticationException : ReviewScoreAuthenticationException
    {
        public TmdbAuthenticationException(string message) : base(message)
        {
        }
    }
}
