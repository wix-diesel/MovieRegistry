using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieCollector.Shared.Authorization;

namespace MovieRegistry.Catalog.API.Controllers;

/// <summary>Reader 認可のもとで画像変換の結果を確認します。</summary>
[ApiController]
[Route("api/v1/images")]
public sealed class ImageProcessingController(IImageUploadDispatcher dispatcher) : ControllerBase
{
    /// <summary>変換待ち・完了・失敗の状態を返します。</summary>
    [HttpGet("{id:long}/processing")]
    [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
    public async Task<ActionResult<ImageDto>> GetAsync(long id, CancellationToken cancellationToken)
    {
        var result = await dispatcher.GetAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }
}
