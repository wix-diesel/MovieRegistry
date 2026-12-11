using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;

namespace MovieRegistry.Catalog.API.Controllers.InternalCatalog;

/// <summary>登録サービス専用の共有ジャンル API。</summary>
/// <param name="service">既存の共有マスタサービス。</param>
[Route("internal/v1/catalog/genres")]
public sealed class InternalCatalogGenresController(IGenreService service) : InternalCatalogControllerBase
{
    /// <summary>共有マスタを検索する。</summary>
    [HttpGet("search")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Get([FromQuery] string? query = null)
    {
        if (query?.Length > 256) return BadRequest("検索文字列が長すぎます。");
        return Respond(await service.SearchGenreDTOsAsync(query), values => values.Select(value => new CatalogNameDto(value.Id, value.Name)).ToList());
    }

    /// <summary>共有マスタを一件登録する。</summary>
    [HttpPost]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Post([FromBody] string value)
    {
        if (!ValidName(value)) return BadRequest("名称は 1〜256 文字で指定してください。");
        return Respond(await service.AddGenreAsync(new GenreDTO { Name = value }),
            item => new CatalogNameDto(item.Id, item.Name), created: true);
    }

    /// <summary>共有マスタを 1〜100 件登録する。</summary>
    [HttpPost("bulk")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> PostBulk([FromBody] List<string> values)
    {
        if (!ValidNames(values)) return BadRequest("有効な名称を 1〜100 件指定してください。");
        return Respond(await service.AddGenresAsync(values.Select(value => new GenreDTO { Name = value }).ToList()),
            items => items.Select(item => new CatalogNameDto(item.Id, item.Name)).ToList());
    }
}
