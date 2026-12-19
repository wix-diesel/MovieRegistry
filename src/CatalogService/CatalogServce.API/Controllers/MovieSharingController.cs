using System.ComponentModel.DataAnnotations;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using DotNext;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.Services;

namespace MovieRegistry.Catalog.API.Controllers;

/// <summary>所有映画の一括共有の変更。</summary>
public sealed record MovieSharingUpdate([property: JsonRequired] bool Enabled);

/// <summary>映画ごとの共有除外の変更。</summary>
public sealed record MovieExclusionUpdate([property: JsonRequired] bool Excluded);

/// <summary>本人の共有設定と、閲覧を許可されたフレンドの映画を扱う。</summary>
[ApiController]
[Route("api/v1/users/me")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class MovieSharingController(IConfiguration configuration, UserContextHelper context,
    MovieSharingService sharing, ILogger<MovieSharingController> logger) : ControllerBase
{
    /// <summary>本人の一括設定を取得する。</summary>
    [HttpGet("movie-sharing")]
    [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
    public Task<ActionResult<MovieSharingSetting>> GetConsentAsync(CancellationToken ct) =>
        ExecuteAsync(user => sharing.ConsentAsync(user.DataOwnerId, null, ct));

    /// <summary>一括設定を更新する。</summary>
    [HttpPut("movie-sharing")]
    [Authorize(Policy = FirebaseHumanDefaults.PersonalWritePolicy)]
    public Task<ActionResult<MovieSharingSetting>> SetConsentAsync(MovieSharingUpdate update, CancellationToken ct) =>
        ExecuteAsync(user => sharing.ConsentAsync(user.DataOwnerId, update.Enabled, ct));

    /// <summary>本人の作品別設定を取得する。</summary>
    [HttpGet("movies/{movieId:long}/sharing")]
    [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
    public Task<ActionResult<MovieSharingState>> GetStateAsync(long movieId, CancellationToken ct) =>
        ExecuteAsync(user => sharing.MovieStateAsync(user.DataOwnerId, movieId, null, ct));

    /// <summary>本人の共有除外を更新する。</summary>
    [HttpPut("movies/{movieId:long}/sharing")]
    [Authorize(Policy = FirebaseHumanDefaults.PersonalWritePolicy)]
    public Task<ActionResult<MovieSharingState>> SetStateAsync(long movieId, MovieExclusionUpdate update,
        CancellationToken ct) =>
        ExecuteAsync(user => sharing.MovieStateAsync(user.DataOwnerId, movieId, update.Excluded, ct));

    /// <summary>映画を所有しているフレンドのうち共有に同意した人を返す。</summary>
    [HttpGet("movies/{movieId:long}/friend-owners")]
    [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
    public Task<ActionResult<FriendOwner[]>> GetOwnersAsync(long movieId, CancellationToken ct) =>
        ExecuteAsync(user => sharing.GetOwnersAsync(user.AppUserId, UserToken(), movieId, ct));

    /// <summary>指定フレンドが共有している所有作品を取得する。</summary>
    [HttpGet("friends/{friendId:guid}/movies")]
    [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
    public Task<ActionResult<SharedMoviePage>> GetMoviesAsync(Guid friendId, CancellationToken ct,
        [FromQuery, Range(1, int.MaxValue / 100)] int page = 1, [FromQuery, Range(1, 100)] int pageSize = 20,
        [FromQuery] bool unownedOnly = false) =>
        ExecuteAsync(user => sharing.GetMoviesAsync(user.AppUserId, user.DataOwnerId, UserToken(),
            friendId, page, pageSize, unownedOnly, ct));

    private string UserToken()
    {
        var header = Request.Headers.Authorization;
        return header.Count == 1 && AuthenticationHeaderValue.TryParse(header[0], out var bearer) &&
            bearer.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) ? bearer.Parameter ?? "" : "";
    }

    private async Task<ActionResult<T>> ExecuteAsync<T>(Func<UserDataContext, Task<Result<T>>> operation)
    {
        if (!configuration.GetValue<bool>("Friends:Enabled")) return NotFound();
        var (owner, error) = await context.ResolveAsync(this);
        if (error is not null) return error;

        var result = await operation(owner);
        if (result.IsSuccessful) return Ok(result.Value);
        if (result.Error is KeyNotFoundException) return NotFound();
        logger.LogError(result.Error, "所有映画の共有状態を確認できませんでした。");
        return Problem(statusCode: 503, title: "所有映画の共有状態を確認できませんでした。");
    }
}
