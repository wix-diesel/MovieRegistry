namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// ある映画をある配信サービスがある提供形態で提供しているという事実を表す行。
    /// 取得成功のたびに映画単位で全置換されるため、行単位の更新履歴は保持しない。
    /// </summary>
    public class MovieWatchProvider
    {
        /// <summary>
        /// 対象となる映画の Id（複合主キーの一部・外部キー）
        /// </summary>
        public long MovieId { get; set; }

        /// <summary>
        /// 提供形態（複合主キーの一部）。TMDB のキーをそのまま保持する（flatrate / free / ads / rent / buy など）
        /// </summary>
        public string OfferType { get; set; } = string.Empty;

        /// <summary>
        /// TMDB の配信サービス ID（複合主キーの一部）
        /// </summary>
        public int TmdbProviderId { get; set; }

        /// <summary>
        /// 映画へのナビゲーションプロパティ
        /// </summary>
        public Movie? Movie { get; set; }

        /// <summary>
        /// 配信サービスの表示名
        /// </summary>
        public string ProviderName { get; set; } = string.Empty;

        /// <summary>
        /// ロゴの相対パス。取得できない場合は null
        /// </summary>
        public string? LogoPath { get; set; }

        /// <summary>
        /// グループ内の表示順（小さいほど上位）
        /// </summary>
        public int DisplayPriority { get; set; }
    }
}
