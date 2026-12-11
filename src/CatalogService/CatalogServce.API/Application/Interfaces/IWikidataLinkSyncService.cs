using DotNext;
using MovieRegistry.Catalog.API.Application.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// Wikidata 経由で映画・人物の外部リンクを取り込むサービス。
    /// </summary>
    public interface IWikidataLinkSyncService
    {
        /// <summary>
        /// 未解決の映画・人物について外部リンクを取得し、保存します。
        /// </summary>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task<Result<WikidataLinkSyncResultDto>> SyncAsync(CancellationToken cancellationToken);
    }
}
