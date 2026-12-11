using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;

namespace MovieRegistry.Catalog.API.Controllers.InternalCatalog;

/// <summary>登録サービス専用のシリーズ API。</summary>
/// <param name="service">既存のシリーズサービス。</param>
[Route("internal/v1/catalog/series")]
public sealed class InternalCatalogSeriesController(ISeriesService service) : InternalCatalogControllerBase
{
    /// <summary>映画の装飾を含めずシリーズを一覧取得する。</summary>
    [HttpGet]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Get() => Respond(await service.GetSeriesAsync(), values => values.Select(Project).ToList());

    /// <summary>個人データや映画一覧を受け取らずシリーズを登録する。</summary>
    [HttpPost]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Post([FromBody] CatalogSeriesDto value)
    {
        if (value.Id != 0 || !ValidName(value.Name)) return BadRequest("シリーズの登録内容が無効です。");
        return Respond(await service.AddSeriesAsync(new SeriesDTO
        {
            Name = value.Name, Description = value.Description, PosterPath = value.PosterPath, BackdropPath = value.BackdropPath
        }), Project, created: true);
    }

    private static CatalogSeriesDto Project(SeriesDTO value) => new()
    {
        Id = value.Id, Name = value.Name, Description = value.Description, PosterPath = value.PosterPath, BackdropPath = value.BackdropPath
    };
}
