using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;

namespace MovieRegistry.Catalog.API.Controllers;

/// <summary>映画ごとのBS・CS放送予定を操作するエンドポイントです。</summary>
[ApiController]
[Route("api/v1/movies/{movieId:long}/broadcasts")]
public class MovieBroadcastsController : ControllerBase
{
    private readonly IMovieBroadcastService _service;

    /// <summary>放送予定コントローラを初期化します。</summary>
    public MovieBroadcastsController(IMovieBroadcastService service) => _service = service;

    /// <summary>放送中および今後30日間の放送予定を取得します。</summary>
    [HttpGet]
    [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
    public async Task<ActionResult<MovieBroadcastListDto>> GetUpcoming(long movieId, CancellationToken cancellationToken)
    {
        var result = await _service.GetUpcomingAsync(movieId, cancellationToken);
        return result.IsSuccessful ? Ok(result.Value) : ToError(result.Error);
    }

    /// <summary>管理用に過去・30日後以降も含めた放送予定を取得します。</summary>
    [HttpGet("management")]
    [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
    public async Task<ActionResult<List<MovieBroadcastDto>>> GetForManagement(long movieId, CancellationToken cancellationToken)
    {
        var result = await _service.GetForManagementAsync(movieId, cancellationToken);
        return result.IsSuccessful ? Ok(result.Value) : ToError(result.Error);
    }

    /// <summary>MovieRegistryまたはTMDBの映画IDを使って放送予定を一括登録します。</summary>
    [HttpPost("~/api/v1/movie-broadcasts/import")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
    public async Task<ActionResult<MovieBroadcastImportResultDto>> Import(MovieBroadcastImportDto input, CancellationToken cancellationToken)
    {
        var result = await _service.ImportAsync(input, cancellationToken);
        return result.IsSuccessful ? Ok(result.Value) : ToError(result.Error);
    }

    /// <summary>放送予定を登録します。</summary>
    [HttpPost]
    [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
    public async Task<ActionResult<MovieBroadcastDto>> Create(long movieId, MovieBroadcastWriteDto input, CancellationToken cancellationToken)
    {
        var result = await _service.CreateAsync(movieId, input, cancellationToken);
        return result.IsSuccessful ? CreatedAtAction(nameof(GetUpcoming), new { movieId }, result.Value) : ToError(result.Error);
    }

    /// <summary>指定した映画の放送予定を更新します。</summary>
    [HttpPut("{id:long}")]
    [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
    public async Task<ActionResult<MovieBroadcastDto>> Update(long movieId, long id, MovieBroadcastWriteDto input, CancellationToken cancellationToken)
    {
        var result = await _service.UpdateAsync(movieId, id, input, cancellationToken);
        return result.IsSuccessful ? Ok(result.Value) : ToError(result.Error);
    }

    /// <summary>指定した映画の放送予定を削除します。</summary>
    [HttpDelete("{id:long}")]
    [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
    public async Task<IActionResult> Delete(long movieId, long id, CancellationToken cancellationToken)
    {
        var result = await _service.DeleteAsync(movieId, id, cancellationToken);
        return result.IsSuccessful ? NoContent() : ToError(result.Error);
    }

    private ObjectResult ToError(Exception error) => error switch
    {
        KeyNotFoundException => NotFound(error.Message),
        ArgumentException => BadRequest(error.Message),
        _ => Problem(statusCode: 500, title: "放送予定を処理できませんでした。"),
    };
}

