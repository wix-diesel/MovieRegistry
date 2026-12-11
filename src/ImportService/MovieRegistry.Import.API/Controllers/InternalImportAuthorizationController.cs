using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Mvc;
using MovieCollector.Shared.Authorization;
using MovieRegistry.Import.API.Application.Services;

namespace MovieRegistry.Import.API.Controllers;

/// <summary>Collector からの照会を受け、保存済みタスクの現在の実行権限を確認する。</summary>
[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[Route(ImportTaskContext.Route)]
[HttpLogging(HttpLoggingFields.None)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[RequestSizeLimit(0)]
[Authorize(Policy = EntraM2MDefaults.ImportTaskVerifyPolicy)]
public sealed class InternalImportAuthorizationController : ControllerBase
{
    /// <summary>タスクの実行権と依頼者の最新権限を照会する。</summary>
    [HttpPost("check")]
    public async Task<IActionResult> Check([FromServices] ImportExecutionAuthorization authorization, CancellationToken ct)
    {
        if (Request.QueryString.HasValue || HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true ||
            !Request.Headers.TryGetValue(ImportTaskContext.HeaderName, out var values) || values.Count != 1 ||
            !ImportTaskContext.TryParse(values[0], out var context))
            return BadRequest();

        var result = await authorization.CheckAsync(context, ct);
        if (!result.TryGet(out var allowed))
            return StatusCode(StatusCodes.Status503ServiceUnavailable);

        return allowed ? NoContent() : StatusCode(StatusCodes.Status403Forbidden);
    }
}
