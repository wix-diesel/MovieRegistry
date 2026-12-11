using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Services;

namespace MovieRegistry.Catalog.API.Controllers.InternalCatalog;

/// <summary>既存の保存・参照境界を維持する内部画像アップロード。削除操作は提供しない。</summary>
/// <param name="images">既存画像サービス。</param>
[Route("internal/v1/catalog")]
[EnableRateLimiting(ImageUploadLimits.PolicyName)]
public sealed class InternalCatalogImagesController(IImageService images) : InternalCatalogControllerBase
{
    /// <summary>既存の映画用 multipart 契約で画像を追加する。</summary>
    [HttpPost("movies/{id:long}/images")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(11 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 11 * 1024 * 1024)]
    public async Task<IActionResult> Movie(long id, IFormFile file, [FromForm] string? description = null)
    {
        if (!ValidUpload(file, "description")) return BadRequest("画像入力が無効です。");
        return Respond(await images.SaveMovieImageFromFileAsync(id, file, description), value => value);
    }

    /// <summary>既存の人物用 multipart 契約で画像を追加する。</summary>
    [HttpPost("persons/{id:long}/images")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(11 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 11 * 1024 * 1024)]
    public async Task<IActionResult> Person(long id, IFormFile file)
    {
        if (!ValidUpload(file)) return BadRequest("画像入力が無効です。");
        return Respond(await images.SaveFromFileAsync(id, file), value => value);
    }

    private bool ValidUpload(IFormFile? file, params string[] fields) =>
        file is { Length: > 0 and <= 10 * 1024 * 1024 } && Request.Form.Files.Count == 1 &&
        string.Equals(file.Name, "file", StringComparison.OrdinalIgnoreCase) &&
        Request.Form.All(pair => fields.Contains(pair.Key, StringComparer.OrdinalIgnoreCase) && pair.Value.Count == 1);
}
