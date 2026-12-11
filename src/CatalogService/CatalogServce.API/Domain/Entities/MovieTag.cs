namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// Movie と Tag の多対多関連を表現する中間エンティティ。
    /// </summary>
    public class MovieTag
    {
        /// <summary>
        /// Movie の主キー
        /// </summary>
        public long MovieId { get; set; }

        /// <summary>
        /// Tag の主キー
        /// </summary>
        public long TagId { get; set; }

        /// <summary>
        /// 関連する Movie エンティティ
        /// </summary>
        public Movie? Movie { get; set; }

        /// <summary>
        /// 関連する Tag エンティティ
        /// </summary>
        public Tag? Tag { get; set; }
    }
}
