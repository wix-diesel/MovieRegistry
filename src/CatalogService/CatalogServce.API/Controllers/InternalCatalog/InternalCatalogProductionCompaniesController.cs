using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;

namespace MovieRegistry.Catalog.API.Controllers.InternalCatalog;

/// <summary>登録サービス専用の共有制作会社 API。</summary>
/// <param name="service">既存の共有マスタサービス。</param>
[Route("internal/v1/catalog/production-companies")]
public sealed class InternalCatalogProductionCompaniesController(IProductionCompanyService service) : InternalCatalogControllerBase
{
    /// <summary>共有マスタを検索する。</summary>
    [HttpGet]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Get()
    {
        return Respond(await service.GetProductionCompanyDTOsAsync(), values => values.Select(value => new CatalogNameDto(value.Id, value.Name)).ToList());
    }

    /// <summary>共有マスタを一件登録する。</summary>
    [HttpPost]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Post([FromBody] string value)
    {
        if (!ValidName(value)) return BadRequest("名称は 1〜256 文字で指定してください。");
        return Respond(await service.AddProductionCompanyAsync(new ProductionCompanyDTO { Name = value }),
            item => new CatalogNameDto(item.Id, item.Name), created: true);
    }

    /// <summary>共有マスタを 1〜100 件登録する。</summary>
    [HttpPost("bulk")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> PostBulk([FromBody] List<string> values)
    {
        if (!ValidNames(values)) return BadRequest("有効な名称を 1〜100 件指定してください。");
        return Respond(await service.AddProductionCompaniesAsync(values.Select(value => new ProductionCompanyDTO { Name = value }).ToList()),
            items => items.Select(item => new CatalogNameDto(item.Id, item.Name)).ToList());
    }
}
