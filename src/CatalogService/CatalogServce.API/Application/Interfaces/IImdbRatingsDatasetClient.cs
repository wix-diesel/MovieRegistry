namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// IMDb が公開している評価データセット（title.ratings.tsv.gz）からレーティングを取得するクライアント。
    /// IMDb には公開のレビュースコア API がないため、公式データセットを定期的に取得して反映する。
    /// </summary>
    public interface IImdbRatingsDatasetClient
    {
        /// <summary>
        /// データセットを取得し、指定した IMDb ID のレーティングだけを抜き出して返します。
        /// データセット全体は数百万行あるため、必要な ID のみを保持します。
        /// データセットに含まれない ID（評価が 1 件もない作品）は戻り値に含まれません。
        /// 取得に失敗した場合は null を返します（部分的な結果は返しません）。
        /// </summary>
        /// <param name="imdbIds">取得したい IMDb ID（例: tt0111161）の集合</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        Task<IReadOnlyDictionary<string, ReviewScoreFetchResult>?> GetRatingsAsync(
            IReadOnlySet<string> imdbIds,
            CancellationToken cancellationToken);
    }
}
