namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// Movie と ProductionCompany の多対多関連を表す中間エンティティ。
    /// </summary>
    public class MovieProductionCompany
    {
        /// <summary>
        /// Movie の識別子
        /// </summary>
        public long MovieId { get; set; }

        /// <summary>
        /// ProductionCompany の識別子
        /// </summary>
        public int ProductionCompanyId { get; set; }

        /// <summary>
        /// 関連する Movie エンティティ
        /// </summary>
        public Movie? Movie { get; set; }

        /// <summary>
        /// 関連する ProductionCompany エンティティ
        /// </summary>
        public ProductionCompany? ProductionCompany { get; set; }
    }
}
