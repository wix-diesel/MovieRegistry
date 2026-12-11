using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;

namespace MovieRegistry.Catalog.API.Controllers.InternalCatalog;

/// <summary>個人評価を受け取らない登録サービス専用の人物 API。</summary>
/// <param name="service">既存の人物サービス。</param>
[Route("internal/v1/catalog/persons")]
public sealed class InternalCatalogPersonsController(IPersonsService service) : InternalCatalogControllerBase
{
    /// <summary>共有属性だけで人物を検索する。</summary>
    [HttpGet("search")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Search([FromQuery] string? query = null, [FromQuery] int skip = 0,
        [FromQuery] int take = 50, [FromQuery] string? sortBy = null, [FromQuery] string? sortOrder = null)
    {
        if (skip < 0 || take is < 1 or > 100 || query?.Length > 256 ||
            (sortBy is not null && !string.Equals(sortBy, "name", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(sortBy, "createdAt", StringComparison.OrdinalIgnoreCase)) ||
            (sortOrder is not null && !string.Equals(sortOrder, "asc", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(sortOrder, "desc", StringComparison.OrdinalIgnoreCase)))
            return BadRequest("人物検索の条件が無効です。");

        var result = string.IsNullOrWhiteSpace(query)
            ? await service.GetPersonsAsync(skip, take, sortBy, sortOrder, userId: null)
            : await service.SearchPersonsByNameAsync(query, skip, take, sortBy, sortOrder, userId: null);
        return Respond(result, value => new CatalogPersonsListDto(value.Page, value.TotalPage, value.TotalResults,
            value.Results.Select(item => new CatalogPersonSummaryDto(item.Id, item.Name, item.EnglishName, item.PrimaryImageUrl)).ToList()));
    }

    /// <summary>TMDB 人物 ID に対応する内部 ID を一括取得する。</summary>
    [HttpGet("tmdb-ids")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> GetPersonIdsByTmdbIds([FromQuery] string ids, CancellationToken cancellationToken)
    {
        if (ids is null || ids.Length > MaxBulkCount * 11 - 1)
            return BadRequest("有効な TMDB 人物 ID を 1〜100 件指定してください。");

        var values = ids.Split(',');
        if (values.Length > MaxBulkCount || !values.All(id =>
            int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var value) &&
            value > 0 && id == value.ToString(CultureInfo.InvariantCulture)))
            return BadRequest("有効な TMDB 人物 ID を 1〜100 件指定してください。");

        return Respond(await service.GetPersonIdsByTmdbIdsAsync(values.Distinct().ToArray(), cancellationToken), value => value);
    }

    /// <summary>TMDB ID が未登録で、名前が一致する人物の内部 ID を取得する。</summary>
    [HttpGet("legacy-tmdb-person")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> FindPersonWithoutTmdbId([FromQuery] string name, CancellationToken cancellationToken)
    {
        if (!ValidName(name))
            return BadRequest("有効な人物名を指定してください。");

        var result = await service.FindPersonIdWithoutTmdbIdAsync(name, cancellationToken);
        if (result.IsSuccessful && result.Value is null)
            return NoContent();

        return Respond(result, value => value);
    }

    /// <summary>共有人物を一件登録する。</summary>
    [HttpPost]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Post([FromBody] CatalogPersonRegisterDto value)
    {
        if (!ValidPerson(value)) return BadRequest("人物の登録内容が無効です。");
        return Respond(await service.AddPersonAsync(value), Project, created: true);
    }

    /// <summary>共有人物を 1〜100 件登録する。</summary>
    [HttpPost("bulk")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> PostBulk([FromBody] List<CatalogPersonRegisterDto> values)
    {
        if (values is not { Count: > 0 and <= MaxBulkCount } || !values.All(ValidPerson))
            return BadRequest("有効な人物を 1〜100 件指定してください。");
        return Respond(await service.AddPersonsAsync(values.Cast<PersonRegisterDto>().ToList()), items => items.Select(Project).ToList());
    }

    private static bool ValidPerson(CatalogPersonRegisterDto? value) =>
        value is not null && ValidName(value.Name) && Enum.IsDefined(value.Gender) &&
        value.ImageUrls is not null && value.ExternalIds is not null &&
        value.ImageUrls.All(image => image is not null) && value.ExternalIds.All(id => id is not null);

    private static CatalogPersonDto Project(PersonDetailDto value) => new(value.Id, value.Name, value.Gender,
        value.EnglishName, value.Birthday, value.DeathDate, value.Biography, value.ImageUrls, value.ExternalIds);
}
