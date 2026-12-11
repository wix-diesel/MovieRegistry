// MovieDetailDto, MovieSummaryDto, MovieCreditsDetailDto, MovieCastCreditDto, MovieCrewCreditDto
// are now in MovieCollector.Shared.DTOs (see GlobalUsings.cs)

namespace MovieRegistry.Catalog.API.Application.DTOs
{
    public class MovieCreateDto
    {
        /// <summary>
        /// 原題
        /// </summary>
        public string OriginalTitle { get; set; } = string.Empty;
        /// <summary>
        /// 邦題
        /// </summary>
        public string Title { get; set; } = string.Empty;
        /// <summary>
        /// 製作国（ISO 3166-1 Alpha-2）
        /// </summary>
        public List<CountryCode> Countries { get; set; } = new();
        /// <summary>
        /// 利用言語（ISO 639-1）
        /// </summary>
        public List<LanguageCode> Languages { get; set; } = new();
        /// <summary>
        /// ジャンルIDリスト
        /// </summary>
        public List<int> GenreIds { get; set; } = new();
        /// <summary>
        /// 公開日
        /// </summary>
        public DateOnly ReleasedDate { get; set; }
        /// <summary>
        /// 上映時間（分）
        /// </summary>
        public int? Runtime { get; set; }
        /// <summary>
        /// 説明
        /// </summary>
        public string Overview { get; set; } = string.Empty;

        /// <summary>
        /// 配役情報（俳優・スタッフ）
        /// </summary>
        public MovieCreditsInputDto Credits { get; set; } = new();
        public List<int> SeriesIds { get; set; } = new();
        public List<long> TagIds { get; set; } = new();
        public List<RegisterImageDTO> Images { get; set; } = new();
        /// <summary>
        /// 外部サービスの ID 一覧
        /// </summary>
        public List<ExternalServiceIdRegisterDTO> ExternalIds { get; set; } = new();

        /// <summary>
        /// 制作会社IDリスト
        /// </summary>
        public List<int> ProductionCompanyIds { get; set; } = new();
    }

    public class MovieUpdateDto
    {
        public long Id { get; set; }
        /// <summary>
        /// 原題
        /// </summary>
        public string OriginalTitle { get; set; } = string.Empty;
        /// <summary>
        /// 邦題
        /// </summary>
        public string Title { get; set; } = string.Empty;
        /// <summary>
        /// 製作国（ISO 3166-1 Alpha-2）
        /// </summary>
        public List<CountryCode> Countries { get; set; } = new();
        /// <summary>
        /// 利用言語（ISO 639-1）
        /// </summary>
        public List<LanguageCode> Languages { get; set; } = new();
        /// <summary>
        /// ジャンルIDリスト
        /// </summary>
        public List<long> GenreIds { get; set; } = new();
        /// <summary>
        /// 公開日
        /// </summary>
        public DateOnly? ReleasedDate { get; set; }
        /// <summary>
        /// 上映時間（分）。null の場合は既存値を保持する
        /// </summary>
        public int? Runtime { get; set; }
        /// <summary>
        /// 説明
        /// </summary>
        public string Overview { get; set; } = string.Empty;

        /// <summary>
        /// 配役情報（俳優・スタッフ）
        /// </summary>
        public MovieCreditsInputDto Credits { get; set; } = new();
        public List<int> SeriesIds { get; set; } = new();
        public List<long> TagIds { get; set; } = new();
        public List<RegisterImageDTO> Images { get; set; } = new();
        /// <summary>
        /// 外部サービスの ID 一覧
        /// </summary>
        public List<ExternalServiceIdUpdateDTO> ExternalIds { get; set; } = new();

        /// <summary>
        /// 制作会社IDリスト
        /// </summary>
        public List<int> ProductionCompanyIds { get; set; } = new();
    }

    /// <summary>
    /// 映画の基本情報のみを更新するための DTO。
    /// クレジット・外部ID・画像には影響しない。
    /// </summary>
    public class MovieBasicInfoUpdateDto
    {
        /// <summary>
        /// 邦題（必須。空白のみは不可）
        /// </summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>
        /// 原題
        /// </summary>
        public string OriginalTitle { get; set; } = string.Empty;

        /// <summary>
        /// 公開日。null の場合は既存値を保持する
        /// </summary>
        public DateOnly? ReleasedDate { get; set; }

        /// <summary>
        /// 上映時間（分）。null 許容。負値は不可
        /// </summary>
        public int? Runtime { get; set; }

        /// <summary>
        /// 製作国（ISO 3166-1 Alpha-2）。空リスト可
        /// </summary>
        public List<CountryCode> Countries { get; set; } = new();

        /// <summary>
        /// 利用言語（ISO 639-1）。空リスト可
        /// </summary>
        public List<LanguageCode> Languages { get; set; } = new();

        /// <summary>
        /// ジャンルIDリスト。空リスト可
        /// </summary>
        public List<long> GenreIds { get; set; } = new();

        /// <summary>
        /// シリーズIDリスト。null の場合は既存のシリーズ関連を保持する（空リストは全解除）
        /// </summary>
        public List<int>? SeriesIds { get; set; }

        /// <summary>
        /// タグIDリスト。null の場合は既存のタグ割り当てを保持する（空リストは全解除）
        /// </summary>
        public List<long>? TagIds { get; set; }

        /// <summary>
        /// 説明
        /// </summary>
        public string Overview { get; set; } = string.Empty;
    }

    /// <summary>
    /// クレジット1件を追加するための DTO。
    /// </summary>
    public class MovieCreditInputDto
    {
        /// <summary>
        /// 人物 ID（必須。存在しない人物は不可）
        /// </summary>
        public long PersonId { get; set; }

        /// <summary>
        /// クレジットのロール。キャストは Cast、スタッフは Crew ポジション
        /// </summary>
        public CreditRole Role { get; set; }

        /// <summary>
        /// 役名（Role が Cast の場合は必須。Crew の場合は空文字）
        /// </summary>
        public string CharacterName { get; set; } = string.Empty;
    }
}

