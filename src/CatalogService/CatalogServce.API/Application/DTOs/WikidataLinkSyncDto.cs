namespace MovieRegistry.Catalog.API.Application.DTOs
{
    /// <summary>
    /// Wikidata 経由で外部リンクを解決する対象の種別。
    /// 種別によって参照する Wikidata プロパティが異なる（作品用 / 人物用）。
    /// </summary>
    public enum WikidataTargetKind
    {
        /// <summary>映画</summary>
        Movie,

        /// <summary>人物</summary>
        Person
    }

    /// <summary>
    /// 外部リンクの解決対象 1 件分の情報。
    /// </summary>
    /// <param name="EntityId">対象の内部 Id（映画または人物）</param>
    /// <param name="ImdbId">対象の IMDb ID（作品は tt…、人物は nm…）</param>
    public record WikidataLinkTarget(long EntityId, string ImdbId);

    /// <summary>
    /// Wikidata から解決した外部リンク 1 件分。
    /// </summary>
    /// <param name="Provider">保存先のプロバイダー</param>
    /// <param name="ExternalId">プロバイダー側の ID</param>
    /// <param name="Url">参照 URL</param>
    public record ResolvedExternalLink(ExternalProvider Provider, string ExternalId, string Url);

    /// <summary>
    /// IMDb ID 1 件に対する Wikidata の解決結果。
    /// </summary>
    /// <param name="ImdbId">問い合わせに使用した IMDb ID</param>
    /// <param name="Links">解決できた外部リンク（Wikidata 自身の QID を含む）</param>
    public record WikidataLookupResult(string ImdbId, IReadOnlyList<ResolvedExternalLink> Links);

    /// <summary>
    /// 外部リンク取り込み 1 回分の実行結果。ログ出力に使用し、API では公開しない。
    /// </summary>
    public class WikidataLinkSyncResultDto
    {
        /// <summary>
        /// 対象件数（映画・人物の合計）
        /// </summary>
        public int TargetCount { get; set; }

        /// <summary>
        /// Wikidata 上で対応する項目が見つかった件数
        /// </summary>
        public int ResolvedCount { get; set; }

        /// <summary>
        /// 実際に追加・更新した外部リンクの件数
        /// </summary>
        public int SavedLinkCount { get; set; }

        /// <summary>
        /// 応答を取得できなかったクエリの件数
        /// </summary>
        public int FailedBatchCount { get; set; }

        /// <summary>
        /// 実行時間
        /// </summary>
        public TimeSpan Elapsed { get; set; }
    }
}
