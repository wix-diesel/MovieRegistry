using DotNext;
using MovieRegistry.Catalog.API.Application.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// TMDB から配信情報を取り込むサービスのインターフェース。
    /// 定期取り込み（バッチ）と登録時取得（1 件）の 2 つの入口を持つ。
    /// </summary>
    public interface IMovieWatchProviderSyncService
    {
        /// <summary>
        /// 取り込み対象の映画について配信情報を取得し、保存します。
        /// </summary>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task<Result<WatchProviderSyncResultDto>> SyncAsync(CancellationToken cancellationToken);

        /// <summary>
        /// 指定した映画 1 件の配信情報を取得し、保存します。
        /// </summary>
        /// <param name="movieId">対象映画の内部 Id</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        /// <returns>内容が変化した場合は true</returns>
        Task<Result<bool>> SyncMovieAsync(long movieId, CancellationToken cancellationToken);
    }
}
