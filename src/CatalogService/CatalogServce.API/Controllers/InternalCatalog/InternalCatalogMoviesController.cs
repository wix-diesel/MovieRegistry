using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Services;

namespace MovieRegistry.Catalog.API.Controllers.InternalCatalog;

/// <summary>登録サービス専用の映画カタログ操作。</summary>
/// <param name="movies">既存映画サービス。</param>
/// <param name="writer">内部の入力・保存境界。</param>
[Route("internal/v1/catalog/movies")]
public sealed class InternalCatalogMoviesController(IMovieService movies, CatalogMovieService writer) : InternalCatalogControllerBase
{
    /// <summary>個人条件を受け付けず共有映画を検索する。</summary>
    [HttpGet("search")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Search([FromQuery] string? query = null, [FromQuery] int skip = 0,
        [FromQuery] int take = 50, [FromQuery] string? sortBy = null, [FromQuery] string? sortOrder = null)
    {
        if (skip < 0 || take is < 1 or > 100 || query?.Length > 256 ||
            (sortBy is not null && !new[] { "title", "releasedDate", "id", "createdAt" }.Contains(sortBy, StringComparer.OrdinalIgnoreCase)) ||
            (sortOrder is not null && !new[] { "asc", "desc" }.Contains(sortOrder, StringComparer.OrdinalIgnoreCase)))
            return BadRequest("映画検索の条件が無効です。");
        var result = string.IsNullOrWhiteSpace(query)
            ? await movies.GetMoviesAsync(skip, take, sortBy, sortOrder, userId: null)
            : await movies.SearchMoviesByTitleAsync(query, skip, take, sortBy, sortOrder, userId: null);
        return Respond(result, value => new CatalogMoviesListDto(value.Page, value.TotalPage, value.TotalResults,
            value.Results.Select(item => new CatalogMovieSummaryDto(item.Id, item.Title, item.OriginalTitle, item.MainImageUrl, item.ReleasedDate, item.Runtime)).ToList()));
    }

    /// <summary>内部 ID で映画の共有詳細を取得する。</summary>
    [HttpGet("{id:long}")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Get(long id) => Respond(await movies.GetMovieByIdAsync(id), CatalogMovieDto.From);

    /// <summary>名前で指定した外部プロバイダーと ID で共有映画を取得する。</summary>
    [HttpGet("external/{provider}/{externalId}")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> GetExternal(string provider, string externalId)
    {
        if (!Enum.GetNames<ExternalProvider>().Contains(provider, StringComparer.OrdinalIgnoreCase) ||
            !Enum.TryParse<ExternalProvider>(provider, true, out var parsed) || parsed == ExternalProvider.Unknown || string.IsNullOrWhiteSpace(externalId))
            return BadRequest("外部 ID が無効です。");
        return Respond(await movies.GetMovieByExternalIdAsync(parsed, externalId), CatalogMovieDto.From);
    }

    /// <summary>共有映画を登録する。</summary>
    [HttpPost]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Post([FromBody] CatalogMovieWriteDto value) => Respond(await writer.SaveAsync(value), CatalogMovieDto.From, created: true);

    /// <summary>既存の置換仕様で共有映画を更新する。個人データを変更しない。</summary>
    [HttpPut("{id:long}")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Put(long id, [FromBody] CatalogMovieWriteDto value) => Respond(await writer.SaveAsync(value, id), CatalogMovieDto.From);
}
