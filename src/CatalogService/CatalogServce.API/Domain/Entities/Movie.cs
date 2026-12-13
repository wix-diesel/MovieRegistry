
namespace MovieRegistry.Catalog.API.Domain.Entities
{
    public class Movie
    {        
        public long Id { get; set; }

        /// <summary>
        /// 原題
        /// </summary>
        public string OriginalTitle { get; set; } = string.Empty;

        /// <summary>
        /// 邦題
        /// </summary>
        public string Title { get; set; } = String.Empty;

        /// <summary>
        /// ジャンル
        /// </summary>
        public List<Genre> Genres { get; set; } = new List<Genre>();

        /// <summary>
        /// シリーズ名
        /// </summary>
        public List<Series> Series { get; set; } = new List<Series>();

        /// <summary>
        /// タグ
        /// </summary>
        public List<Tag> Tags { get; set; } = new List<Tag>();

        /// <summary>
        /// 製作国（ISO 3166-1 Alpha-2）
        /// </summary>
        public List<CountryCode> Countries { get; set; } = new List<CountryCode>();

        /// <summary>
        /// 利用言語（ISO 639-1）
        /// </summary>
        public List<LanguageCode> Languages { get; set; } = new List<LanguageCode>();

        /// <summary>
        /// 公開日
        /// </summary>
        public DateOnly ReleasedDate { get; set; }

        /// <summary>放送予定の入力に含まれる製作年。</summary>
        public int? BroadcastProductionYear { get; set; }

        /// <summary>
        /// 上映時間（分）
        /// </summary>
        public int? Runtime { get; set; }

        /// <summary>
        /// 説明
        /// </summary>
        public string Overview { get; set; } = string.Empty;

        /// <summary>
        /// 写真
        /// </summary>
        public List<Image> Images { get; set; } = new List<Image>();

        /// <summary>
        /// この映画に紐づく外部サービス側の ID 一覧
        /// </summary>
        public List<ExternalServiceId> ExternalIds { get; set; } = new List<ExternalServiceId>();

        /// <summary>
        /// 外部サービスから取得したレビュースコア（提供元ごとに最大1件）
        /// </summary>
        public List<MovieReviewScore> ExternalReviewScores { get; set; } = new List<MovieReviewScore>();

        /// <summary>
        /// 日本で視聴できる配信サービス（提供形態ごとに 1 行）。取得のたびに全置換される
        /// </summary>
        public List<MovieWatchProvider> WatchProviders { get; set; } = new List<MovieWatchProvider>();

        /// <summary>
        /// 配信情報の取得状態。一度も取得を試みていない場合は null
        /// </summary>
        public MovieWatchProviderState? WatchProviderState { get; set; }

        public List<MovieCredit> Credits { get; set; } = new List<MovieCredit>();

        /// <summary>
        /// 制作会社
        /// </summary>
        public List<ProductionCompany> ProductionCompanies { get; set; } = new List<ProductionCompany>();

        /// <summary>
        /// 登録日時（UTC）
        /// </summary>
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// 更新日時（UTC）
        /// </summary>
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}

