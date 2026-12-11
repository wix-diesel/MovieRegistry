namespace MovieRegistry.Catalog.API.Application.DTOs
{
    public class CountryDTO
    {
        /// <summary>
        /// 国名のISO値
        /// </summary>
        /// <example>JP</example>
        public string IsoCode { get; set; } = "";

        /// <summary>
        /// 国名
        /// </summary>
        /// <example>日本</example>
        public string Name { get; set; } = "";
    }
}
