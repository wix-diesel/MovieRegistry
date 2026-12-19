using System.ComponentModel.DataAnnotations;
using DotNext;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using UserManager.API.Application.Services;

namespace UserManager.API.Controllers;

/// <summary>アプリ外で交換した相手のフレンドコード。</summary>
public sealed class FriendRegistrationInput
{
    /// <summary>相手のコード。</summary>
    [Required, MaxLength(32)]
    public required string Code { get; init; }
}

/// <summary>最新の権限を確認した本人だけが操作できるフレンド登録。</summary>
[ApiController]
[Route("api/v1/users/me")]
[Authorize(Policy = FirebaseHumanDefaults.CurrentPolicy)]
[HttpLogging(HttpLoggingFields.None)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class FriendsController(FriendService friends) : ControllerBase
{
    private Guid Actor => Guid.Parse(User.FindFirst("app_user_id")!.Value);

    /// <summary>自分のコードを初回だけ発行して取得する。</summary>
    [HttpGet("friend-code")]
    public async Task<IActionResult> GetCode(CancellationToken ct) =>
        Respond(await friends.GetCodeAsync(Actor, false, ct), code => Ok(new { code }));

    /// <summary>既存のフレンドを維持して自分のコードを差し替える。</summary>
    [HttpPost("friend-code/regenerate")]
    [EnableRateLimiting("FriendRegistration")]
    public async Task<IActionResult> Regenerate(CancellationToken ct) =>
        Respond(await friends.GetCodeAsync(Actor, true, ct), code => Ok(new { code }));

    /// <summary>コードを登録し、相互登録の成立有無だけを返す。</summary>
    [HttpPost("friends")]
    [EnableRateLimiting("FriendRegistration")]
    public async Task<IActionResult> Register([FromBody] FriendRegistrationInput input, CancellationToken ct) =>
        Respond(await friends.RegisterAsync(Actor, input.Code, ct), mutual => Ok(new { mutual }));

    /// <summary>有効な相互フレンドを取得する。</summary>
    [HttpGet("friends")]
    public async Task<IActionResult> List(CancellationToken ct) =>
        Respond(await friends.ListAsync(Actor, ct), items => Ok(items));

    /// <summary>本人と対象との登録を双方から解除する。</summary>
    [HttpDelete("friends/{userId:guid}")]
    public async Task<IActionResult> Remove(Guid userId, CancellationToken ct) =>
        Respond(await friends.RemoveAsync(Actor, userId, ct), _ => NoContent());

    private IActionResult Respond<T>(Result<T> result, Func<T, IActionResult> success) =>
        result.IsSuccessful ? success(result.Value) :
        result.Error is ArgumentException ? BadRequest() : StatusCode(StatusCodes.Status503ServiceUnavailable);
}
