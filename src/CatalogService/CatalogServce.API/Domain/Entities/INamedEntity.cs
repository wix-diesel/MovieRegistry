namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// 名前で一意に識別されるマスタデータのエンティティ。
    /// ジャンル・タグ・制作会社のように「名前で既存を解決して一括追加する」処理を共通化するために使う。
    /// </summary>
    public interface INamedEntity
    {
        /// <summary>マスタデータの名称。</summary>
        string Name { get; set; }
    }
}
