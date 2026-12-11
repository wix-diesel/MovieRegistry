// PersonSummaryDto, PersonDetailDto, PersonMovieCreditsDto, PersonCastMovieCreditDto, PersonCrewMovieCreditDto
// are now in MovieCollector.Shared.DTOs (see GlobalUsings.cs)

using System.ComponentModel.DataAnnotations;

namespace MovieRegistry.Catalog.API.Application.DTOs
{
    /// <summary>
    /// Person登録の DTO（record）。
    /// </summary>
    public record PersonRegisterDto
    {
        [Display(Name = "名前")]
        public string Name { get; init; } = string.Empty;

        public Gender Gender { get; init; }

        [Display(Name = "英語名")]
        public string? EnglishName { get; init; }

        [Display(Name = "誕生日")]
        public DateOnly? Birthday { get; init; }

        [Display(Name = "死亡日")]
        public DateOnly? DeathDate { get; init; }

        [Display(Name = "説明")]
        public string Biography { get; init; } = string.Empty;

        /// <summary>
        /// 画像 URL の全件リスト
        /// </summary>
        public List<RegisterImageDTO> ImageUrls { get; set; } = new List<RegisterImageDTO>();

        /// <summary>
        /// 外部IDの一覧（TMDB / IMDB / そのほか）
        /// </summary>
        public List<ExternalServiceIdRegisterDTO> ExternalIds { get; set; } = new List<ExternalServiceIdRegisterDTO>();
    }

    /// <summary>
    /// 詳細表示用の DTO（record）。
    /// Images 全件を渡す想定。
    /// </summary>
    public record PersonUpdateDto
    {
        public long Id { get; init; }

        [Display(Name = "名前")]
        public string Name { get; init; } = string.Empty;

        public Gender Gender { get; init; }

        [Display(Name = "英語名")]
        public string? EnglishName { get; init; }

        [Display(Name = "誕生日")]
        public DateOnly? Birthday { get; init; }

        [Display(Name = "死亡日")]
        public DateOnly? DeathDate { get; init; }

        [Display(Name = "説明")]
        public string Biography { get; init; } = string.Empty;

        /// <summary>
        /// 画像 URL の全件リスト
        /// </summary>
        public List<ImageUpdateDTO> ImageUrls { get; set; } = new List<ImageUpdateDTO>();

        /// <summary>
        /// 外部IDの一覧（TMDB / IMDB / そのほか）
        /// </summary>
        public List<ExternalServiceIdUpdateDTO> ExternalIds { get; set; } = new List<ExternalServiceIdUpdateDTO>();

        /// <summary>
        /// タグIDリスト。null の場合は既存のタグ割り当てを保持する（空リストは全解除）
        /// </summary>
        public List<long>? TagIds { get; init; }
    }
}
