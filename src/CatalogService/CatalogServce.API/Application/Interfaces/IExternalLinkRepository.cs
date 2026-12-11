using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// 外部リンク（<see cref="ExternalServiceId"/>）に関するデータアクセスを提供するリポジトリ。
    /// </summary>
    public interface IExternalLinkRepository
    {
        /// <summary>
        /// IMDb ID を持ち、かつ Wikidata ID が未解決の対象を取得します。
        /// 解決済みのものは対象から外れるため、専用の進捗テーブルを持たずに取り込みが収束します。
        /// </summary>
        /// <param name="kind">対象種別</param>
        /// <param name="limit">取得件数の上限</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task<List<WikidataLinkTarget>> GetUnresolvedTargetsAsync(
            WikidataTargetKind kind,
            int limit,
            CancellationToken cancellationToken);

        /// <summary>
        /// 解決した外部リンクを追加または更新します。
        /// </summary>
        /// <param name="kind">対象種別</param>
        /// <param name="entityId">対象の内部 Id</param>
        /// <param name="links">保存する外部リンク</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task<ExternalLinkUpsertResult> UpsertLinksAsync(
            WikidataTargetKind kind,
            long entityId,
            IReadOnlyList<ResolvedExternalLink> links,
            CancellationToken cancellationToken);
    }

    /// <summary>
    /// 外部リンク保存の結果。
    /// </summary>
    /// <param name="SavedCount">追加・更新した件数</param>
    /// <param name="ExternalIds">保存後の対象が持つ外部 ID の全件（キャッシュ無効化に使用）</param>
    public record ExternalLinkUpsertResult(int SavedCount, IReadOnlyList<ExternalServiceId> ExternalIds);
}
