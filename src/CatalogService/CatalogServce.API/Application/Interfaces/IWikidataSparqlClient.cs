using MovieRegistry.Catalog.API.Application.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// Wikidata Query Service から IMDb ID をキーに外部リンクを解決するクライアント。
    /// </summary>
    public interface IWikidataSparqlClient
    {
        /// <summary>
        /// 複数の IMDb ID をまとめて 1 クエリで問い合わせ、解決できた項目だけを返します。
        /// Wikidata 上に対応する項目がない ID は結果に含まれません。
        /// クエリ自体が失敗した場合（通信エラー・再試行上限到達など）は null を返します。
        /// </summary>
        /// <param name="kind">対象種別（参照するプロパティが作品用・人物用で異なる）</param>
        /// <param name="imdbIds">問い合わせる IMDb ID</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task<IReadOnlyList<WikidataLookupResult>?> LookupAsync(
            WikidataTargetKind kind,
            IReadOnlyList<string> imdbIds,
            CancellationToken cancellationToken);
    }
}
