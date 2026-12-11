// ImageDTO is now an alias for MovieCollector.Shared.DTOs.ImageDto (see GlobalUsings.cs)

namespace MovieRegistry.Catalog.API.Application.DTOs
{
    public class ImageUpdateDTO
    {
        public long? Id { get; set; }

        /// <summary>
        /// 画像のURLまたはパス
        /// </summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>
        /// 画像の説明（任意）
        /// </summary>
        public string? Description { get; set; }
    }

    public class RegisterImageDTO
    {
        /// <summary>
        /// 画像のURLまたはパス
        /// </summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>
        /// 画像の説明（任意）
        /// </summary>
        public string? Description { get; set; }
    }
}
