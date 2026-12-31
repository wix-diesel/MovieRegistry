using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieCollector.Shared.Authorization;
using MovieCollector.Shared.DTOs;
using MovieRegistry.Catalog.API.Application.Services;

namespace MovieRegistry.Catalog.API.Controllers.InternalCatalog;

/// <summary>放送予定バッチの映画照合と書込みを行う内部 API。</summary>
[Route("internal/v1/catalog/broadcast-imports")]
public sealed class InternalBroadcastImportsController(BroadcastImportService imports) : InternalCatalogControllerBase
{
    /// <summary>登録済みの映画との照合結果を返す。</summary>
    [HttpGet("movie")]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Lookup([FromQuery] long? movieId, [FromQuery] long? tmdbId,
        [FromQuery] string? title, [FromQuery] int? year, CancellationToken ct) =>
        Respond(await imports.LookupAsync(movieId, tmdbId, title, year, ct), value => value);

    /// <summary>現在の実行権を持つタスクに確定済みの放送予定バッチ結果を返す。</summary>
    [HttpPost("receipt")]
    [RequestSizeLimit(0)]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> GetReceipt(CancellationToken ct)
    {
        if (HttpContext.Items[typeof(ImportTaskContext)] is not ImportTaskContext task)
            return StatusCode(StatusCodes.Status403Forbidden);
        var outcome = await imports.GetCommittedAsync(task.TaskId, ct);
        return outcome is null ? NoContent() : Ok(outcome);
    }

    /// <summary>認証済みの人間のタスクに対して放送予定と映画をまとめて登録する。</summary>
    [HttpPost]
    [RequestSizeLimit(8 * 1024 * 1024)]
    [Authorize(Policy = EntraM2MDefaults.CatalogImportPolicy)]
    public async Task<IActionResult> Apply(List<BroadcastImportPlanRow> rows, CancellationToken ct) =>
        HttpContext.Items[typeof(ImportTaskContext)] is ImportTaskContext task
            ? Respond(await imports.ApplyAsync(task.TaskId, rows, ct), value => value)
            : StatusCode(StatusCodes.Status403Forbidden);
}
