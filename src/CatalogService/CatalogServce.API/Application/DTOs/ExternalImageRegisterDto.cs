using System.ComponentModel.DataAnnotations;

namespace MovieRegistry.Catalog.API.Application.DTOs
{
    /// <summary>
    /// 外部サービス（TMDB 等）の画像 URL を登録するリクエスト DTO。
    /// </summary>
    public record ExternalImageRegisterDto
    {
        /// <summary>外部サービスの画像 URL。</summary>
        [Required]
        public string Url { get; init; } = string.Empty;

        /// <summary>画像の種別（"poster" / "backdrop" 等）を表す説明。任意。</summary>
        public string? Description { get; init; }
    }

    /// <summary>
    /// 映画画像の種別（Description）を更新するリクエスト DTO。
    /// </summary>
    public record UpdateImageDescriptionDto
    {
        /// <summary>画像の種別（"poster" / "backdrop" 等）を表す説明。null または空文字で未指定に戻せます。</summary>
        public string? Description { get; init; }
    }
}
