using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using UserManager.API.Application.Services;

namespace UserManager.API.Controllers;

/// <summary>DB から最新権限を確認した管理者向けのユーザー一覧、ロール・利用状態変更、Claims 同期 API。</summary>
[Route("api/v1/admin/users")]
[ApiController]
[Authorize(Policy = FirebaseHumanDefaults.AdminCurrentPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class FirebaseAdminUsersController(FirebaseAdminUserService service) : ControllerBase
{
    /// <summary>ページングしたユーザー一覧、サマリと同期状態を返す。</summary>
    [HttpGet]
    public async Task<ActionResult<AdminUserListResponseDto>> GetUsersAsync(
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await service.GetUsersAsync(User, page, pageSize, ct);
        return result.IsSuccessful ? Ok(result.Value) : this.MapAdminError(result.Error!);
    }

    /// <summary>ETag で指定された版のユーザーのロールを変更する。</summary>
    [HttpPut("{userId:guid}/role")]
    public async Task<ActionResult<AdminUserListItemDto>> UpdateRoleAsync(
        Guid userId, [FromBody] FirebaseAdminRoleUpdateDto input, CancellationToken ct)
    {
        var operationId = Request.ReadOperationId();
        if (operationId is null)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_idempotency_key");
        if (Request.ReadIfMatch() is not { } version)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_if_match");

        var result = await service.UpdateRoleAsync(User, userId, input, version, operationId, ct);
        return result.IsSuccessful ? UserChangeResponse(userId, result.Value) : this.MapAdminError(result.Error!);
    }

    /// <summary>ユーザーの利用を停止するか、再開を受け付ける。</summary>
    [HttpPut("{userId:guid}/status")]
    public async Task<ActionResult<AdminUserListItemDto>> UpdateStatusAsync(
        Guid userId, [FromBody] FirebaseAdminStatusUpdateDto input, CancellationToken ct)
    {
        var operationId = Request.ReadOperationId();
        if (operationId is null)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_idempotency_key");
        if (Request.ReadIfMatch() is not { } version)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_if_match");

        var result = await service.UpdateStatusAsync(User, userId, input, version, operationId, ct);
        return result.IsSuccessful ? UserChangeResponse(userId, result.Value) : this.MapAdminError(result.Error!);
    }

    /// <summary>ユーザーと関連データを保持したまま論理削除する。</summary>
    [HttpDelete("{userId:guid}")]
    public async Task<ActionResult<AdminUserListItemDto>> DeleteAsync(Guid userId,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] FirebaseAdminUserDeleteDto? input, CancellationToken ct)
    {
        var operationId = Request.ReadOperationId();
        if (operationId is null)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_idempotency_key");
        if (Request.ReadIfMatch() is not { } version)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_if_match");

        var result = await service.DeleteAsync(User, userId, input?.Reason, version, operationId, ct);
        return result.IsSuccessful ? UserChangeResponse(userId, result.Value, deleted: true) : this.MapAdminError(result.Error!);
    }

    private ActionResult UserChangeResponse(Guid userId, AdminUserListItemDto user, bool deleted = false)
    {
        Response.Headers.ETag = user.ETag;
        if (user.ClaimsSync is { DesiredVersion: not null, IsSynced: false })
            return AcceptedAtRoute(nameof(GetClaimsSyncAsync), new { userId }, user);
        return deleted ? NoContent() : Ok(user);
    }

    /// <summary>現在の Claims 同期状態を返す。</summary>
    [HttpGet("{userId:guid}/claims-sync", Name = nameof(GetClaimsSyncAsync))]
    public async Task<ActionResult<AdminClaimsSyncStateDto>> GetClaimsSyncAsync(Guid userId, CancellationToken ct)
    {
        var result = await service.GetSyncStateAsync(User, userId, ct);
        return result.IsSuccessful ? Ok(result.Value) : this.MapAdminError(result.Error!);
    }

    /// <summary>現在の DB 値への同期を再度実行する。</summary>
    [HttpPost("{userId:guid}/claims-sync")]
    public async Task<ActionResult<AdminClaimsSyncStateDto>> ResyncAsync(Guid userId, CancellationToken ct)
    {
        if (Request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true || Request.Query.Count != 0)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "unexpected_sync_input");
        var operationId = Request.ReadOperationId();
        if (operationId is null)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_idempotency_key");

        var result = await service.ResyncAsync(User, userId, operationId, ct);
        if (!result.IsSuccessful)
            return this.MapAdminError(result.Error!);
        return result.Value.IsSynced
            ? Ok(result.Value)
            : AcceptedAtRoute(nameof(GetClaimsSyncAsync), new { userId }, result.Value);
    }

    /// <summary>旧管理 API による直接作成を拒否し、招待発行経路を案内する。</summary>
    [HttpPost]
    public ActionResult CreateAsync() => this.AdminProblem(StatusCodes.Status409Conflict, "invitation_flow_required",
        "/api/v1/admin/invitations で招待を発行してください。");
}
