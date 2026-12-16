using System.Text;
using MovieRegistry.Import.API.Application.Parsers;
using DotNext;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Import.API.Application.DTOs;
using MovieRegistry.Import.API.Application.Services;

namespace MovieRegistry.Import.API.Controllers;

/// <summary>放送予定 を確認し、依頼者の履歴に登録する。</summary>
[ApiController]
[Route("api/v1/broadcast-imports")]
[RequestSizeLimit(BroadcastImportApplicationService.MaxRequestBytes)]
public sealed class BroadcastImportsController(BroadcastImportApplicationService imports) : ControllerBase
{
    /// <summary>登録前の映画照合と放送予定の内訳を返す。</summary>
    [HttpPost("preview")]
    [Consumes("application/json")]
    [Authorize(FirebaseHumanDefaults.WriterCurrentPolicy)]
    public async Task<IActionResult> Preview(BroadcastImportRequest request, CancellationToken ct)
    {
        if (RegisterAuthorization.GetRequester(User) is null) return Forbid();
        var result = await imports.PreviewAsync(request, ct);
        return result.IsSuccessful ? Ok(result.Value) : Error(result);
    }

    /// <summary>ジョブを受付し、依頼者の進捗確認先を返す。</summary>
    [HttpPost]
    [Consumes("application/json")]
    [Authorize(FirebaseHumanDefaults.WriterCurrentPolicy)]
    public async Task<IActionResult> Create(BroadcastImportRequest request, CancellationToken ct)
    {
        if (RegisterAuthorization.GetRequester(User) is not { } requester) return Forbid();
        var result = await imports.EnqueueAsync(request, requester, ct);
        return result.IsSuccessful ? AcceptedAtRoute("ImportTaskStatus",
            new { taskId = result.Value }, new { taskId = result.Value }) : Error(result);
    }

    /// <summary>ファイルの放送予定を確認する。</summary>
    [HttpPost("preview"), Consumes("multipart/form-data")]
    [Authorize(FirebaseHumanDefaults.WriterCurrentPolicy)]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> PreviewFile([FromForm] BroadcastImportFileRequest form, CancellationToken ct)
        => ReadFile(form, Preview, ct);

    /// <summary>ファイルの放送予定を登録する。</summary>
    [HttpPost, Consumes("multipart/form-data")]
    [Authorize(FirebaseHumanDefaults.WriterCurrentPolicy)]
    [ApiExplorerSettings(IgnoreApi = true)]
    public Task<IActionResult> CreateFile([FromForm] BroadcastImportFileRequest form, CancellationToken ct)
        => ReadFile(form, Create, ct);

    /// <summary>ファイルを解析し、既存の確認または登録処理に渡す。</summary>
    private async Task<IActionResult> ReadFile(BroadcastImportFileRequest form,
        Func<BroadcastImportRequest, CancellationToken, Task<IActionResult>> next, CancellationToken ct)
    {
        if (RegisterAuthorization.GetRequester(User) is null) return Forbid();
        if (form.File.Length > 1024 * 1024)
            return StatusCode(413, new { code = "broadcast_input", detail = "ファイルは1MB以下にしてください。" });

        BroadcastInput input;
        try
        {
            using var stream = form.File.OpenReadStream();
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), false);
            var text = (await reader.ReadToEndAsync(ct)).TrimStart('\uFEFF');
            IBroadcastImportParser parser = Path.GetExtension(form.File.FileName).ToLowerInvariant() switch
            {
                ".csv" => new BroadcastCsvParser(),
                ".json" => new BroadcastJsonParser(),
                ".txt" when form.File.FileName == "paste.txt" => text.TrimStart().StartsWith('{') || text.TrimStart().StartsWith('[')
                    ? new BroadcastJsonParser() : new BroadcastCsvParser(),
                _ => throw new ArgumentException("CSVまたはJSONファイルを指定してください。")
            };
            input = parser.Parse(text);
        }
        catch (DecoderFallbackException)
        {
            return BadRequest(new { code = "broadcast_input", detail = "文字コードはUTF-8を使用してください。" });
        }
        catch (ArgumentException error)
        {
            return BadRequest(new { code = "broadcast_input", detail = error.Message });
        }
        if (input.Errors.Count > 0)
        {
            var detail = string.Join(" / ", input.Errors.Take(5).Select(e => $"{e.LineNumber}行目（{e.Field}）{e.Message}"));
            return BadRequest(new { code = "broadcast_input", detail, errors = input.Errors });
        }
        var source = form.File.FileName == "paste.txt" ? null : Path.GetFileName(form.File.FileName);
        return await next(new(input.Items, source, form.RegisterMissingMovies, form.RegisterWithoutTmdb), ct);
    }

    private IActionResult Error<T>(Result<T> result) => result.Error switch
    {
        ArgumentException error => BadRequest(new ProblemDetails { Status = 400, Detail = error.Message }),
        ImportPayloadTooLargeException => Problem(statusCode: 413, detail: "放送予定 JSON がサイズの上限を超えています。"),
        _ => Problem(statusCode: 503, detail: "放送予定の登録サービスを利用できません。")
    };
}
