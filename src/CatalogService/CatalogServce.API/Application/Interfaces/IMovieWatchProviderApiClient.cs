using MovieRegistry.Catalog.API.Application.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// TMDB から映画の配信情報を取得するクライアントのインターフェース。
    /// </summary>
    public interface IMovieWatchProviderApiClient
    {
        /// <summary>
        /// 指定した TMDB ID の作品について、日本の配信情報を取得します。
        /// </summary>
        /// <remarks>
        /// 戻り値が <c>null</c> の場合は<b>取得失敗</b>（通信エラー・404・5xx・解析不能）を意味し、
        /// 既存の配信情報と最終取得日時を保持したまま最終試行日時のみを更新してください。
        /// 戻り値の <see cref="WatchProviderFetchResult.Offers"/> が空の場合は
        /// <b>取得成功・日本の配信 0 件</b>を意味し、配信情報を空に置き換えてください。
        /// 認証エラー（401 / 403）は <see cref="TmdbAuthenticationException"/> をスローします。
        /// </remarks>
        /// <param name="tmdbId">TMDB における作品 ID</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task<WatchProviderFetchResult?> GetWatchProvidersAsync(string tmdbId, CancellationToken cancellationToken);
    }
}
