using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UserManager.API.Application.Services;

namespace UserManager.API.Controllers;

/// <summary>登録前から閲覧できる公開済み文書を提供する。</summary>
[ApiController]
[Authorize(Policy = FirebaseHumanDefaults.SignedInPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DocumentsController(DocumentVersionService service) : ControllerBase
{
    /// <summary>利用規約またはプライバシーポリシーの指定版を返す。</summary>
    [HttpGet("api/v1/documents/{kind}/versions/{version:int}")]
    public async Task<ActionResult<DocumentVersionDto>> GetAsync(string kind, int version, CancellationToken ct)
    {
        var result = await service.GetAsync(kind, version, ct);
        if (!result.IsSuccessful)
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable);

        return result.Value is null ? NotFound() : Ok(result.Value);
    }
}
