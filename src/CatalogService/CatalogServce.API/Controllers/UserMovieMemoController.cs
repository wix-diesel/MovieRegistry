using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.Services;

namespace MovieRegistry.Catalog.API.Controllers;

/// <summary>本人専用の映画メモを管理する。</summary>
[ApiController]
[Route("api/v1/users/me/movies/{movieId:long}/memo")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class UserMovieMemoController(
    UserContextHelper context, UserMovieMemoService service, ILogger<UserMovieMemoController> logger) : ControllerBase
{
    /// <summary>本人のメモを取得する。</summary>
    [HttpGet]
    [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
    public async Task<ActionResult<UserMovieMemoDto>> GetAsync(long movieId, CancellationToken ct)
    {
        var (owner, error) = await context.ResolveAsync(this);
        if (error is not null) return error;

        var result = await service.GetAsync(owner.DataOwnerId, movieId, ct);
        if (!result.IsSuccessful) return Failed(result.Error, movieId);
        return result.Value is null ? NotFound() : Ok(new UserMovieMemoDto(owner.AppUserId, movieId, result.Value));
    }

    /// <summary>本人のメモを保存する。</summary>
    [HttpPut]
    [Authorize(Policy = FirebaseHumanDefaults.PersonalWritePolicy)]
    public async Task<ActionResult<UserMovieMemoDto>> PutAsync(long movieId, UpsertUserMovieMemoDto dto, CancellationToken ct)
    {
        var (owner, error) = await context.ResolveAsync(this);
        if (error is not null) return error;

        var result = await service.SaveAsync(owner.DataOwnerId, movieId, dto.Memo, ct);
        if (!result.IsSuccessful) return Failed(result.Error, movieId);
        return result.Value ? Ok(new UserMovieMemoDto(owner.AppUserId, movieId, dto.Memo)) : NotFound();
    }

    /// <summary>本人のメモだけを削除する。</summary>
    [HttpDelete]
    [Authorize(Policy = FirebaseHumanDefaults.PersonalWritePolicy)]
    public async Task<IActionResult> DeleteAsync(long movieId, CancellationToken ct)
    {
        var (owner, error) = await context.ResolveAsync(this);
        if (error is not null) return error;

        var result = await service.DeleteAsync(owner.DataOwnerId, movieId, ct);
        return result.IsSuccessful ? NoContent() : Failed(result.Error, movieId);
    }

    private ActionResult Failed(Exception error, long movieId)
    {
        logger.LogError(error, "映画メモの操作に失敗しました。MovieId={MovieId}", movieId);
        return StatusCode(500, "映画メモの操作に失敗しました。");
    }
}
