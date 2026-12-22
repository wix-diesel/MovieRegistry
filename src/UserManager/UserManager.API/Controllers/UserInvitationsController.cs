using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Mvc;
using UserManager.API.Application.Services;
using UserManager.API.Infrastructure.Authorization;

namespace UserManager.API.Controllers;

/// <summary>管理者から権限を与えられた一般ユーザーのアプリ招待を扱う。</summary>
[ApiController]
[Route("api/v1")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[HttpLogging(HttpLoggingFields.None)]
public sealed class UserInvitationsController(FirebaseAdminInvitationService invitations) : ControllerBase
{
    /// <summary>最新の管理者権限で対象ユーザーの招待権限を更新する。</summary>
    [HttpPut("admin/users/{userId:guid}/invitation-permission")]
    [Authorize(Policy = FirebaseCurrentAuthorizationExtensions.InvitationAdminCurrentPolicy)]
    public async Task<ActionResult<AdminUserListItemDto>> SetPermissionAsync(
        Guid userId, [FromBody] UserInvitationPermissionDto input, [FromServices] FirebaseAdminUserService users, CancellationToken ct)
    {
        if (Request.ReadOperationId() is not { } operationId)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_idempotency_key");
        if (Request.ReadIfMatch() is not { } version)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_if_match");

        var result = await users.UpdateInvitationPermissionAsync(User, userId, input.CanInvite, version, operationId, ct);
        if (!result.IsSuccessful)
            return this.MapAdminError(result.Error!);
        Response.Headers.ETag = result.Value.ETag;
        return Ok(result.Value);
    }

    /// <summary>本人がアプリ招待を発行できるか確認する。</summary>
    [HttpGet("users/me/invitation-permission")]
    [Authorize(Policy = FirebaseCurrentAuthorizationExtensions.InvitationCurrentPolicy)]
    public async Task<ActionResult<UserInvitationPermissionDto>> GetPermissionAsync(CancellationToken ct)
    {
        var result = await invitations.CanInviteAsync(User, ct);
        return result.IsSuccessful ? Ok(new UserInvitationPermissionDto(result.Value)) : this.MapAdminError(result.Error!);
    }

    /// <summary>本人の権限を再確認し、初回だけ招待 URL を返す。</summary>
    [HttpPost("users/me/invitations")]
    [Authorize(Policy = FirebaseCurrentAuthorizationExtensions.InvitationCurrentPolicy)]
    public async Task<ActionResult<AdminInvitationIssuedDto>> IssueAsync([FromBody] UserInvitationCreateDto input, CancellationToken ct)
    {
        if (Request.ReadOperationId() is not { } operationId)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_idempotency_key");
        var result = await invitations.IssueAsUserAsync(User, input.Email, operationId, ct);
        if (!result.IsSuccessful)
            return this.MapAdminError(result.Error!);
        return result.Value.Url is null ? Ok(result.Value) : StatusCode(StatusCodes.Status201Created, result.Value);
    }
}
