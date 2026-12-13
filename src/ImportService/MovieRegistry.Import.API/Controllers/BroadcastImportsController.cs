using DotNext;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Import.API.Application.DTOs;
using MovieRegistry.Import.API.Application.Services;

namespace MovieRegistry.Import.API.Controllers;

/// <summary>放送予定の JSON を確認し、依頼者の履歴に登録する。</summary>
[ApiController]
[Route("api/v1/broadcast-imports")]
[RequestSizeLimit(BroadcastImportApplicationService.MaxRequestBytes)]
public sealed class BroadcastImportsController(BroadcastImportApplicationService imports) : ControllerBase
{
    /// <summary>登録前の映画照合と放送予定の内訳を返す。</summary>
    [HttpPost("preview")]
    [Authorize(FirebaseHumanDefaults.WriterCurrentPolicy)]
    public async Task<IActionResult> Preview(BroadcastImportRequest request, CancellationToken ct)
    {
        if (RegisterAuthorization.GetRequester(User) is null) return Forbid();
        var result = await imports.PreviewAsync(request, ct);
        return result.IsSuccessful ? Ok(result.Value) : Error(result);
    }

    /// <summary>ジョブを受付し、依頼者の進捗確認先を返す。</summary>
    [HttpPost]
    [Authorize(FirebaseHumanDefaults.WriterCurrentPolicy)]
    public async Task<IActionResult> Create(BroadcastImportRequest request, CancellationToken ct)
    {
        if (RegisterAuthorization.GetRequester(User) is not { } requester) return Forbid();
        var result = await imports.EnqueueAsync(request, requester, ct);
        return result.IsSuccessful ? AcceptedAtRoute("ImportTaskStatus",
            new { taskId = result.Value }, new { taskId = result.Value }) : Error(result);
    }

    private IActionResult Error<T>(Result<T> result) => result.Error switch
    {
        ArgumentException error => BadRequest(new ProblemDetails { Status = 400, Detail = error.Message }),
        ImportPayloadTooLargeException => Problem(statusCode: 413, detail: "放送予定 JSON がサイズの上限を超えています。"),
        _ => Problem(statusCode: 503, detail: "放送予定の登録サービスを利用できません。")
    };
}
