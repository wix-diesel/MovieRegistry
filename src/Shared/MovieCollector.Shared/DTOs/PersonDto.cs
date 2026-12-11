using MovieCollector.Shared.Enums;
using System.ComponentModel.DataAnnotations;

namespace MovieCollector.Shared.DTOs
{
    /// <summary>
    /// ページネーション付き人物一覧の DTO（record）。
    /// </summary>
    public record PersonsListDto
    {
        public int Page { get; init; }
        public int TotalPage { get; init; }
        public int TotalResults { get; init; }
        public List<PersonSummaryDto> Results { get; init; } = new();
    }

    /// <summary>
    /// 一覧表示（サマリー）用の DTO（record）。
    /// Images の先頭要素のみを UI に渡す想定。
    /// </summary>
    public record PersonSummaryDto
    {
        public long Id { get; init; }

        [Display(Name = "名前")]
        public string Name { get; init; } = string.Empty;

        [Display(Name = "英語名")]
        public string? EnglishName { get; init; }

        /// <summary>
        /// Images の先頭 URL（存在しなければ null）
        /// </summary>
        [Display(Name = "先頭画像URL")]
        public string? PrimaryImageUrl { get; set; }
    }

    /// <summary>
    /// 詳細表示用の DTO（record）。
    /// Images 全件を渡す想定。
    /// </summary>
    public record PersonDetailDto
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
        [Display(Name = "画像URL一覧")]
        public List<ImageDto> ImageUrls { get; init; } = new List<ImageDto>();

        /// <summary>
        /// 外部IDの一覧（TMDB / IMDB / そのほか）
        /// </summary>
        public List<ExternalServiceIdDto> ExternalIds { get; init; } = new List<ExternalServiceIdDto>();

        /// <summary>
        /// 付与されたタグの一覧
        /// </summary>
        public List<TagDto> Tags { get; init; } = new List<TagDto>();
    }

    /// <summary>
    /// 人物が出演した映画（キャスト）の情報
    /// </summary>
    public class PersonCastMovieCreditDto
    {
        public long MovieId { get; set; }
        public string MovieTitle { get; set; } = string.Empty;
        public string MovieOriginalTitle { get; set; } = string.Empty;
        public string? MovieImageUrl { get; set; }

        /// <summary>
        /// 役名
        /// </summary>
        public string CharacterName { get; set; } = string.Empty;

        /// <summary>
        /// 制作年
        /// </summary>
        public int? ReleaseYear { get; set; }

        /// <summary>
        /// 現在のユーザーのレビュースコア（未評価の場合は null）
        /// </summary>
        public int? ReviewScore { get; set; }

        /// <summary>
        /// 現在のユーザーが所有しているか
        /// </summary>
        public bool Owned { get; set; }
    }

    /// <summary>
    /// 人物がスタッフとして関わった映画の情報
    /// </summary>
    public class PersonCrewMovieCreditDto
    {
        public long MovieId { get; set; }
        public string MovieTitle { get; set; } = string.Empty;
        public string MovieOriginalTitle { get; set; } = string.Empty;
        public string? MovieImageUrl { get; set; }

        /// <summary>
        /// 担当職種
        /// </summary>
        public string Job { get; set; } = string.Empty;

        /// <summary>
        /// 制作年
        /// </summary>
        public int? ReleaseYear { get; set; }

        /// <summary>
        /// 現在のユーザーのレビュースコア（未評価の場合は null）
        /// </summary>
        public int? ReviewScore { get; set; }

        /// <summary>
        /// 現在のユーザーが所有しているか
        /// </summary>
        public bool Owned { get; set; }
    }

    /// <summary>
    /// 人物に関連する映画のクレジット情報（キャスト・スタッフ分類済み）
    /// </summary>
    public class PersonMovieCreditsDto
    {
        /// <summary>
        /// 演者として関わった映画
        /// </summary>
        public List<PersonCastMovieCreditDto> Cast { get; set; } = new();

        /// <summary>
        /// スタッフとして関わった映画
        /// </summary>
        public List<PersonCrewMovieCreditDto> Crew { get; set; } = new();
    }
}
