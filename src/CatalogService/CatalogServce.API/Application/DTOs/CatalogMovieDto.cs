using System.Text.Json.Serialization;

namespace MovieRegistry.Catalog.API.Application.DTOs;

/// <summary>個人装飾を持たない映画の内部入力。入れ子も未知フィールドを拒否する。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogMovieWriteDto
{
    /// <summary>更新対象。省略または経路の ID と一致する値。</summary>
    public long? Id { get; init; }
    /// <summary>邦題。</summary>
    public string Title { get; init; } = "";
    /// <summary>原題。</summary>
    public string OriginalTitle { get; init; } = "";
    /// <summary>製作国。</summary>
    public List<CountryCode> Countries { get; init; } = [];
    /// <summary>言語。</summary>
    public List<LanguageCode> Languages { get; init; } = [];
    /// <summary>ジャンル ID。</summary>
    public List<int> GenreIds { get; init; } = [];
    /// <summary>公開日。更新時の null は既存値を保持する。</summary>
    public DateOnly? ReleasedDate { get; init; }
    /// <summary>上映時間。更新時の null は既存値を保持する。</summary>
    public int? Runtime { get; init; }
    /// <summary>あらすじ。</summary>
    public string Overview { get; init; } = "";
    /// <summary>クレジット。</summary>
    public CatalogCreditsInputDto Credits { get; init; } = new();
    /// <summary>シリーズ ID。</summary>
    public List<int> SeriesIds { get; init; } = [];
    /// <summary>映画用共有タグ ID。</summary>
    public List<long> TagIds { get; init; } = [];
    /// <summary>画像参照。保存元や画像 ID は指定できない。</summary>
    public List<CatalogImageReferenceDto> Images { get; init; } = [];
    /// <summary>外部識別子。登録時は一つ以上を必須とする。</summary>
    public List<CatalogExternalIdDto> ExternalIds { get; init; } = [];
    /// <summary>制作会社 ID。</summary>
    public List<int> ProductionCompanyIds { get; init; } = [];
}

/// <summary>保存元を指定できない画像参照。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogImageReferenceDto : RegisterImageDTO;

/// <summary>既存の外部 ID 入力だけを受け取る。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogExternalIdDto : ExternalServiceIdUpdateDTO;

/// <summary>内部登録用クレジット。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogCreditsInputDto
{
    /// <summary>俳優。</summary>
    public List<CatalogCastInputDto> Cast { get; init; } = [];
    /// <summary>スタッフ。</summary>
    public List<CatalogCrewInputDto> Crew { get; init; } = [];
}

/// <summary>俳優の共有属性だけの入力。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogCastInputDto : MovieCastCreditInputDto;

/// <summary>スタッフの共有属性だけの入力。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class CatalogCrewInputDto : MovieCrewCreditInputDto;

/// <summary>個人データとシリーズ内の映画一覧を含まない映画詳細。</summary>
public sealed class CatalogMovieDto
{
    /// <summary>映画 ID。</summary>
    public long Id { get; init; }
    /// <summary>邦題。</summary>
    public string Title { get; init; } = "";
    /// <summary>原題。</summary>
    public string OriginalTitle { get; init; } = "";
    /// <summary>製作国。</summary>
    public List<CountryCode> Countries { get; init; } = [];
    /// <summary>言語。</summary>
    public List<LanguageCode> Languages { get; init; } = [];
    /// <summary>公開日。</summary>
    public DateOnly ReleasedDate { get; init; }
    /// <summary>上映時間。</summary>
    public int? Runtime { get; init; }
    /// <summary>あらすじ。</summary>
    public string Overview { get; init; } = "";
    /// <summary>ジャンル。</summary>
    public List<CatalogNameDto> Genres { get; init; } = [];
    /// <summary>シリーズ。</summary>
    public List<CatalogSeriesDto> Series { get; init; } = [];
    /// <summary>共有タグ。</summary>
    public List<CatalogTagDto> Tags { get; init; } = [];
    /// <summary>共有画像。</summary>
    public List<ImageDto> Images { get; init; } = [];
    /// <summary>外部識別子。</summary>
    public List<ExternalServiceIdDto> ExternalIds { get; init; } = [];
    /// <summary>クレジット。</summary>
    public MovieCreditsDetailDto Credits { get; init; } = new();
    /// <summary>制作会社。</summary>
    public List<CatalogNameDto> ProductionCompanies { get; init; } = [];

    /// <summary>既存詳細の共有項目だけを投影する。</summary>
    public static CatalogMovieDto From(MovieDetailDto value) => new()
    {
        Id = value.Id, Title = value.Title, OriginalTitle = value.OriginalTitle,
        Countries = value.Countries, Languages = value.Languages, ReleasedDate = value.ReleasedDate,
        Runtime = value.Runtime, Overview = value.Overview, Images = value.Images, ExternalIds = value.ExternalIds,
        Credits = value.Credits, Genres = value.Genres.Select(item => new CatalogNameDto(item.Id, item.Name)).ToList(),
        Series = value.Series.Select(item => new CatalogSeriesDto { Id = item.Id, Name = item.Name,
            PosterPath = item.PosterPath, BackdropPath = item.BackdropPath, Description = item.Description }).ToList(),
        Tags = value.Tags.Where(item => item.Kind == TagKind.Movie).Select(item => new CatalogTagDto(item.Id, item.Name, item.Kind)).ToList(),
        ProductionCompanies = value.ProductionCompanies.Select(item => new CatalogNameDto(item.Id, item.Name)).ToList()
    };
}

/// <summary>個人データを持たない映画検索項目。</summary>
/// <param name="Id">映画 ID。</param>
/// <param name="Title">邦題。</param>
/// <param name="OriginalTitle">原題。</param>
/// <param name="MainImageUrl">先頭画像。</param>
/// <param name="ReleasedDate">公開日。</param>
/// <param name="Runtime">上映時間。</param>
public sealed record CatalogMovieSummaryDto(long Id, string Title, string OriginalTitle, string? MainImageUrl, DateOnly ReleasedDate, int? Runtime);

/// <summary>内部映画検索結果。</summary>
/// <param name="Page">ページ。</param>
/// <param name="TotalPage">総ページ数。</param>
/// <param name="TotalResults">総件数。</param>
/// <param name="Results">共有項目だけの一覧。</param>
public sealed record CatalogMoviesListDto(int Page, int TotalPage, int TotalResults, List<CatalogMovieSummaryDto> Results);
