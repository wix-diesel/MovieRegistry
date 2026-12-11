namespace MovieRegistry.Catalog.API.Application.DTOs
{
    /// <summary>
    /// 配信情報の取り込み対象となる映画 1 件分の情報。
    /// </summary>
    /// <param name="MovieId">対象映画の内部 Id</param>
    /// <param name="ExternalId">TMDB における作品 ID</param>
    public record WatchProviderTarget(long MovieId, string ExternalId);

    /// <summary>
    /// TMDB から取得した配信サービス 1 件分の情報。
    /// </summary>
    /// <param name="OfferType">提供形態（TMDB のキーをそのまま保持する）</param>
    /// <param name="TmdbProviderId">TMDB の配信サービス ID</param>
    /// <param name="ProviderName">配信サービスの表示名</param>
    /// <param name="LogoPath">ロゴの相対パス。取得できない場合は null</param>
    /// <param name="DisplayPriority">グループ内の表示順（小さいほど上位）</param>
    public record WatchProviderOffer(
        string OfferType,
        int TmdbProviderId,
        string ProviderName,
        string? LogoPath,
        int DisplayPriority);

    /// <summary>
    /// 映画 1 件分の配信情報の取得結果。
    /// この型の <c>null</c> は「取得失敗」を、<see cref="Offers"/> が空の値は
    /// 「取得成功・日本の配信 0 件」を表す。両者の区別が本フィーチャーの中核である。
    /// </summary>
    /// <param name="WatchPageUrl">TMDB の視聴ページ URL。取得できない場合は null</param>
    /// <param name="Offers">取得した配信サービス</param>
    public record WatchProviderFetchResult(string? WatchPageUrl, IReadOnlyList<WatchProviderOffer> Offers);

    /// <summary>
    /// 配信情報取り込み 1 回分の実行結果。ログ出力に使用し、API では公開しない。
    /// </summary>
    public class WatchProviderSyncResultDto
    {
        /// <summary>
        /// 対象件数
        /// </summary>
        public int TargetCount { get; set; }

        /// <summary>
        /// 取得・保存に成功した件数
        /// </summary>
        public int SuccessCount { get; set; }

        /// <summary>
        /// 失敗（スキップ）した件数
        /// </summary>
        public int FailureCount { get; set; }

        /// <summary>
        /// 内容が変化して更新された件数
        /// </summary>
        public int UpdatedCount { get; set; }

        /// <summary>
        /// 実行時間
        /// </summary>
        public TimeSpan Elapsed { get; set; }
    }
}
