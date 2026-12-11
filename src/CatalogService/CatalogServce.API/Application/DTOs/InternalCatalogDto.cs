using System.Text.Json.Serialization;

namespace MovieRegistry.Catalog.API.Application.DTOs;

/// <summary>個人データを含まない共有マスタ。</summary>
/// <param name="Id">マスタ ID。</param>
/// <param name="Name">名称。</param>
public sealed record CatalogNameDto(long Id, string Name);

/// <summary>共有タグの内部応答。</summary>
/// <param name="Id">タグ ID。</param>
/// <param name="Name">名称。</param>
/// <param name="Kind">共有タグ種別。</param>
public sealed record CatalogTagDto(long Id, string Name, TagKind Kind);

/// <summary>映画や個人情報の装飾を持たないシリーズ契約。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CatalogSeriesDto
{
    /// <summary>シリーズ ID。登録時は未指定または 0。</summary>
    public int Id { get; init; }
    /// <summary>名称。</summary>
    public string Name { get; init; } = "";
    /// <summary>ポスターの参照先。</summary>
    public string? PosterPath { get; init; }
    /// <summary>背景画像の参照先。</summary>
    public string? BackdropPath { get; init; }
    /// <summary>シリーズの説明。</summary>
    public string? Description { get; init; }
}

/// <summary>既存の共有人物入力を再利用し、個人フィールドを追加できない登録契約。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CatalogPersonRegisterDto : PersonRegisterDto;

/// <summary>個人評価を持たない人物検索の項目。</summary>
/// <param name="Id">人物 ID。</param>
/// <param name="Name">名前。</param>
/// <param name="EnglishName">英語名。</param>
/// <param name="PrimaryImageUrl">先頭画像の参照先。</param>
public sealed record CatalogPersonSummaryDto(long Id, string Name, string? EnglishName, string? PrimaryImageUrl);

/// <summary>内部の人物検索結果。</summary>
/// <param name="Page">現在のページ。</param>
/// <param name="TotalPage">総ページ数。</param>
/// <param name="TotalResults">総件数。</param>
/// <param name="Results">共有人物情報だけの一覧。</param>
public sealed record CatalogPersonsListDto(int Page, int TotalPage, int TotalResults, List<CatalogPersonSummaryDto> Results);

/// <summary>人物登録の内部応答。個人評価・所有情報を含めない。</summary>
/// <param name="Id">人物 ID。</param>
/// <param name="Name">名前。</param>
/// <param name="Gender">性別。</param>
/// <param name="EnglishName">英語名。</param>
/// <param name="Birthday">誕生日。</param>
/// <param name="DeathDate">死亡日。</param>
/// <param name="Biography">経歴。</param>
/// <param name="ImageUrls">共有画像。</param>
/// <param name="ExternalIds">外部識別子。</param>
public sealed record CatalogPersonDto(long Id, string Name, Gender Gender, string? EnglishName,
    DateOnly? Birthday, DateOnly? DeathDate, string Biography, List<ImageDto> ImageUrls, List<ExternalServiceIdDto> ExternalIds);
