namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// Person と Tag の多対多関連を表現する中間エンティティ。
    /// </summary>
    public class PersonTag
    {
        /// <summary>
        /// Person の主キー
        /// </summary>
        public long PersonId { get; set; }

        /// <summary>
        /// Tag の主キー
        /// </summary>
        public long TagId { get; set; }

        /// <summary>
        /// 関連する Person エンティティ
        /// </summary>
        public Person? Person { get; set; }

        /// <summary>
        /// 関連する Tag エンティティ
        /// </summary>
        public Tag? Tag { get; set; }
    }
}
