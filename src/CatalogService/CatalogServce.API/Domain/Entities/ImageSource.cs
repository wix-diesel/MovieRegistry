namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// 画像の保存元を示す列挙型。
    /// </summary>
    public enum ImageSource
    {
        /// <summary>MovieCollector が管理するストレージ（Azure Blob Storage 等）に保存された画像。</summary>
        LocalStorage = 0,

        /// <summary>TMDB 等の外部サービスの URL を参照する画像。</summary>
        External = 1,
    }
}
