using MovieCollector.Shared.Enums;

namespace MovieCollector.Shared.DTOs
{
    public class MovieDetailDto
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
        /// ジャンル
        /// </summary>
        public List<GenreDto> Genres { get; set; } = new();

        /// <summary>
        /// 公開日
        /// </summary>
        public DateOnly ReleasedDate { get; set; }

        /// <summary>
        /// 上映時間（分）
        /// </summary>
        public int? Runtime { get; set; }

        /// <summary>
        /// 所持状態
        /// </summary>
        public bool IsOwned { get; set; }

        /// <summary>
        /// 説明
        /// </summary>
        public string Overview { get; set; } = string.Empty;

        /// <summary>
        /// TMDB のレビュースコア（0.0〜10.0）。未取得または投票なしの場合は null
        /// </summary>
        public decimal? TmdbReviewScore { get; set; }

        /// <summary>
        /// TMDB のレビュースコアの投票数。未取得または投票なしの場合は null
        /// </summary>
        public int? TmdbVoteCount { get; set; }

        /// <summary>
        /// IMDb のレビュースコア（0.0〜10.0）。未取得または投票なしの場合は null
        /// </summary>
        public decimal? ImdbReviewScore { get; set; }

        /// <summary>
        /// IMDb のレビュースコアの投票数。未取得または投票なしの場合は null
        /// </summary>
        public int? ImdbVoteCount { get; set; }

        /// <summary>
        /// 配役情報
        /// </summary>
        public MovieCreditsDetailDto Credits { get; set; } = new();
        public List<SeriesDto> Series { get; set; } = new();
        public List<TagDto> Tags { get; set; } = new();
        public List<ImageDto> Images { get; set; } = new();
        /// <summary>
        /// 外部サービスの ID 一覧
        /// </summary>
        public List<ExternalServiceIdDto> ExternalIds { get; set; } = new();

        /// <summary>
        /// 制作会社
        /// </summary>
        public List<ProductionCompanyDto> ProductionCompanies { get; set; } = new();

        /// <summary>
        /// 日本で視聴できる配信サービス。提供形態ごとにグループ化・整列済み。
        /// 未取得または配信 0 件の場合は空リスト（null にはしない）
        /// </summary>
        public List<MovieWatchProviderGroupDto> WatchProviders { get; set; } = new();

        /// <summary>
        /// TMDB の視聴ページ URL。取得できていない場合は null
        /// </summary>
        public string? WatchPageUrl { get; set; }
    }

    /// <summary>
    /// 映画に紐づく外部レビュースコアの表示用 DTO。
    /// </summary>
    public class MovieExternalReviewScoresDto
    {
        /// <summary>
        /// TMDB のレビュースコア（0.0〜10.0）。未取得または投票なしの場合は null
        /// </summary>
        public decimal? TmdbReviewScore { get; set; }

        /// <summary>
        /// TMDB のレビュースコアの投票数。未取得または投票なしの場合は null
        /// </summary>
        public int? TmdbVoteCount { get; set; }

        /// <summary>
        /// IMDb のレビュースコア（0.0〜10.0）。未取得または投票なしの場合は null
        /// </summary>
        public decimal? ImdbReviewScore { get; set; }

        /// <summary>
        /// IMDb のレビュースコアの投票数。未取得または投票なしの場合は null
        /// </summary>
        public int? ImdbVoteCount { get; set; }
    }

    /// <summary>
    /// 映画に紐づく配信情報の表示用 DTO。
    /// </summary>
    public class MovieWatchProvidersResponseDto
    {
        /// <summary>
        /// 日本で視聴できる配信サービス。提供形態ごとにグループ化・整列済み。
        /// 未取得または配信 0 件の場合は空リスト（null にはしない）
        /// </summary>
        public List<MovieWatchProviderGroupDto> WatchProviders { get; set; } = new();

        /// <summary>
        /// TMDB の視聴ページ URL。取得できていない場合は null
        /// </summary>
        public string? WatchPageUrl { get; set; }
    }

    /// <summary>
    /// 配信サービス 1 件分の表示情報
    /// </summary>
    public class MovieWatchProviderDto
    {
        /// <summary>
        /// TMDB の配信サービス ID
        /// </summary>
        public int ProviderId { get; set; }

        /// <summary>
        /// 配信サービスの表示名
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// ロゴの絶対 URL。取得できない場合は null
        /// </summary>
        public string? LogoUrl { get; set; }
    }

    /// <summary>
    /// 提供形態ごとにまとめた配信サービスのグループ。配信サービスが 0 件のグループは生成しない
    /// </summary>
    public class MovieWatchProviderGroupDto
    {
        /// <summary>
        /// TMDB の提供形態キー（flatrate / free / ads / rent / buy / それ以外）
        /// </summary>
        public string OfferType { get; set; } = string.Empty;

        /// <summary>
        /// 日本語の表示ラベル。未知のキーはキー名そのもの
        /// </summary>
        public string Label { get; set; } = string.Empty;

        /// <summary>
        /// そのグループに属する配信サービス（1 件以上）
        /// </summary>
        public List<MovieWatchProviderDto> Providers { get; set; } = new();
    }

    /// <summary>
    /// 映画に紐づく配役情報（俳優・スタッフ）
    /// </summary>
    public class MovieCreditsDetailDto
    {
        /// <summary>
        /// 俳優クレジット一覧
        /// </summary>
        public List<MovieCastCreditDto> Cast { get; set; } = new();

        /// <summary>
        /// スタッフクレジット一覧
        /// </summary>
        public List<MovieCrewCreditDto> Crew { get; set; } = new();
    }

    /// <summary>
    /// 俳優クレジット
    /// </summary>
    public class MovieCastCreditDto
    {
        public long PersonId { get; set; }

        /// <summary>
        /// 役名
        /// </summary>
        public string CharacterName { get; set; } = string.Empty;

        /// <summary>
        /// 人物名
        /// </summary>
        public string PersonName { get; set; } = string.Empty;

        /// <summary>
        /// 人物の主要画像URL
        /// </summary>
        public string? PersonImageUrl { get; set; }
    }

    /// <summary>
    /// スタッフクレジット
    /// </summary>
    public class MovieCrewCreditDto
    {
        public long PersonId { get; set; }

        /// <summary>
        /// 担当職種
        /// </summary>
        public string Job { get; set; } = string.Empty;

        /// <summary>
        /// 人物名
        /// </summary>
        public string PersonName { get; set; } = string.Empty;

        /// <summary>
        /// 人物の主要画像URL
        /// </summary>
        public string? PersonImageUrl { get; set; }
    }

    /// <summary>
    /// ページネーション情報を含む映画一覧レスポンス
    /// </summary>
    public record MoviesList
    {
        /// <summary>
        /// 現在のページ番号（1始まり）
        /// </summary>
        public int Page { get; init; }

        /// <summary>
        /// 合計ページ数
        /// </summary>
        public int TotalPage { get; init; }

        /// <summary>
        /// 合計作品数
        /// </summary>
        public int TotalResults { get; init; }

        /// <summary>
        /// 現在ページの映画一覧
        /// </summary>
        public List<MovieSummaryDto> Results { get; init; } = new();
    }

    public class MovieSummaryDto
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
        /// 映画画像の先頭URL（存在しなければ null）
        /// </summary>
        public string? MainImageUrl { get; set; }

        /// <summary>
        /// 公開日
        /// </summary>
        public DateOnly ReleasedDate { get; set; }

        /// <summary>
        /// 上映時間（分）
        /// </summary>
        public int? Runtime { get; set; }

        /// <summary>
        /// 製作国（ISO 3166-1 Alpha-2）
        /// </summary>
        public List<CountryCode> Countries { get; set; } = new();

        /// <summary>
        /// 利用言語（ISO 639-1）
        /// </summary>
        public List<LanguageCode> Languages { get; set; } = new();

        /// <summary>
        /// ジャンル
        /// </summary>
        public List<GenreDto> Genres { get; set; } = new();

        /// <summary>
        /// 現在のユーザーが所有しているかどうか（未認証時は常に false）
        /// </summary>
        public bool Owned { get; set; }

        /// <summary>
        /// 現在のユーザーのレビュースコア（1〜10）。未評価または未認証時は null
        /// </summary>
        public int? ReviewScore { get; set; }

        /// <summary>
        /// TMDB のレビュースコア（0.0〜10.0）。未取得または投票なしの場合は null
        /// </summary>
        public decimal? TmdbReviewScore { get; set; }
    }
}
