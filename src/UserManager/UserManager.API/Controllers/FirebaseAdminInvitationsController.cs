using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using UserManager.API.Application.Services;
using UserManager.API.Infrastructure.Authorization;

namespace UserManager.API.Controllers;

/// <summary>最新の Firebase 管理者権限で招待を管理する。</summary>
[Route("api/v1/admin/invitations")]
[ApiController]
[Authorize(Policy = FirebaseCurrentAuthorizationExtensions.InvitationAdminCurrentPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[HttpLogging(HttpLoggingFields.None)]
public sealed class FirebaseAdminInvitationsController(FirebaseAdminInvitationService service) : ControllerBase
{
    /// <summary>状態で絞り込んだ招待の概要を返す。</summary>
    [HttpGet]
    public async Task<ActionResult<AdminInvitationListDto>> ListAsync([FromQuery] string? status,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
    {
        var result = await service.ListAsync(User, status, page, pageSize, ct);
        return result.IsSuccessful ? Ok(result.Value) : this.MapAdminError(result.Error!);
    }

    /// <summary>招待を発行し、初回だけ URL を返す。</summary>
    [HttpPost]
    public async Task<ActionResult<AdminInvitationIssuedDto>> IssueAsync(
        [FromBody] AdminInvitationCreateDto input, CancellationToken ct)
    {
        if (Request.ReadOperationId() is not { } operationId)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_idempotency_key");

        var result = await service.IssueAsync(User, input, operationId, ct);
        return result.IsSuccessful ? Issued(result.Value) : this.MapAdminError(result.Error!);
    }

    /// <summary>指定された版の未受諾招待を無効化する。</summary>
    [HttpDelete("{id:guid}")]
    public async Task<ActionResult> RevokeAsync(Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] AdminInvitationRevokeDto? input, CancellationToken ct)
    {
        if (Request.ReadOperationId() is not { } operationId)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_idempotency_key");
        if (Request.ReadIfMatch() is not { } version)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_if_match");

        var result = await service.RevokeAsync(User, id, input?.Reason, version, operationId, ct);
        return result.IsSuccessful ? NoContent() : this.MapAdminError(result.Error!);
    }

    /// <summary>旧招待を無効にして、連絡先・ロール・対象ユーザーを引き継ぐ招待を作る。</summary>
    [HttpPost("{id:guid}/reissue")]
    public async Task<ActionResult<AdminInvitationIssuedDto>> ReissueAsync(Guid id, CancellationToken ct)
    {
        if (Request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody == true || Request.Query.Count != 0)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "unexpected_reissue_input");
        if (Request.ReadOperationId() is not { } operationId)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_idempotency_key");
        if (Request.ReadIfMatch() is not { } version)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_if_match");

        var result = await service.ReissueAsync(User, id, version, operationId, ct);
        return result.IsSuccessful ? Issued(result.Value) : this.MapAdminError(result.Error!);
    }

    private ActionResult Issued(AdminInvitationIssuedDto result) =>
        result.Url is null ? Ok(result) : StatusCode(StatusCodes.Status201Created, result);
}
