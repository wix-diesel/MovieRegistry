namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// 映画制作会社エンティティ。
    /// </summary>
    public class ProductionCompany : INamedEntity
    {
        public int Id { get; set; }

        /// <summary>
        /// 制作会社名
        /// </summary>
        public string Name { get; set; } = string.Empty;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
