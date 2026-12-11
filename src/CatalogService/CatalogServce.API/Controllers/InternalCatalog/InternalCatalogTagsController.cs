using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;

namespace MovieRegistry.Catalog.API.Controllers.InternalCatalog;

/// <summary>共有タグだけを扱う登録サービス専用 API。</summary>
/// <param name="service">既存のタグサービス。</param>
[Route("internal/v1/catalog/tags")]
public sealed class InternalCatalogTagsController(ITagService service) : InternalCatalogControllerBase
{
    /// <summary>映画・人物の共有タグを取得する。</summary>
    [HttpGet]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Get([FromQuery] string? kind = null)
    {
        if (!TryKind(kind, out var resolved)) return BadRequest("共有タグの種別が無効です。");
        return Respond(await service.GetTagsAsync(resolved), values => values.Select(Project).ToList());
    }

    /// <summary>共有タグを一件登録する。</summary>
    [HttpPost]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Post([FromBody] string value, [FromQuery] string? kind = null)
    {
        if (!TryKind(kind, out var resolved) || !ValidName(value)) return BadRequest("共有タグの登録内容が無効です。");
        return Respond(await service.AddTagAsync(new TagDTO { Name = value }, resolved), Project, created: true);
    }

    /// <summary>共有タグを 1〜100 件登録する。</summary>
    [HttpPost("bulk")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> PostBulk([FromBody] List<string> values, [FromQuery] string? kind = null)
    {
        if (!TryKind(kind, out var resolved) || !ValidNames(values)) return BadRequest("共有タグを 1〜100 件指定してください。");
        return Respond(await service.AddTagsAsync(values.Select(value => new TagDTO { Name = value }).ToList(), resolved),
            items => items.Select(Project).ToList());
    }

    private static bool TryKind(string? value, out TagKind kind)
    {
        kind = TagKind.Movie;
        if (value is null || string.Equals(value, "Movie", StringComparison.OrdinalIgnoreCase)) return true;
        if (!string.Equals(value, "Person", StringComparison.OrdinalIgnoreCase)) return false;
        kind = TagKind.Person;
        return true;
    }

    private static CatalogTagDto Project(TagDTO value) => new(value.Id, value.Name, value.Kind);
}
