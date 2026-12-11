namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// Movie と Series の間の多対多関連を表す中間エンティティ。
    /// </summary>
    public class MovieSeries
    {
        /// <summary>
        /// Movie の主キー
        /// </summary>
        public long MovieId { get; set; }

        /// <summary>
        /// Series の主キー
        /// </summary>
        public int SeriesId { get; set; }

        /// <summary>
        /// シリーズ内の表示位置。未設定の作品は設定済みの作品の後に表示します。
        /// </summary>
        public int? DisplayOrder { get; set; }

        /// <summary>
        /// 関連する Movie エンティティ
        /// </summary>
        public Movie? Movie { get; set; }

        /// <summary>
        /// 関連する Series エンティティ
        /// </summary>
        public Series? Series { get; set; }
    }
}
