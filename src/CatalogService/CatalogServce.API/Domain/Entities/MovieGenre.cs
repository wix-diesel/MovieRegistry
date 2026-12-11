namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// Movie と Genre の多対多関連を表す中間エンティティ。
    /// </summary>
    public class MovieGenre
    {
        /// <summary>
        /// Movie の識別子
        /// </summary>
        public long MovieId { get; set; }

        /// <summary>
        /// Genre の識別子
        /// </summary>
        public int GenreId { get; set; }

        /// <summary>
        /// 関連する Movie エンティティ
        /// </summary>
        public Movie? Movie { get; set; }

        /// <summary>
        /// 関連する Genre エンティティ
        /// </summary>
        public Genre? Genre { get; set; }
    }
}
