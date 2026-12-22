using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Mvc;
using UserManager.API.Application.Services;
using UserManager.API.Infrastructure.Authorization;

namespace UserManager.API.Controllers;

/// <summary>本人確認済みの招待を最新の管理者権限で確定する。</summary>
[ApiController]
[Route("api/v1/admin/invitations/{id:guid}/approve")]
[Authorize(Policy = FirebaseCurrentAuthorizationExtensions.InvitationAdminCurrentPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[HttpLogging(HttpLoggingFields.None)]
public sealed class InvitationApprovalController(InvitationApprovalService service) : ControllerBase
{
    /// <summary>紐付けを確定し、Claims の配布が完了していなければ 202 を返す。</summary>
    [HttpPost]
    public async Task<ActionResult<AdminInvitationApprovalDto>> ApproveAsync(Guid id,
        [FromBody] AdminInvitationApproveDto input, CancellationToken ct)
    {
        if (Request.ReadOperationId() is not { } key)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_idempotency_key");
        if (Request.ReadIfMatch() is not { } version)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_if_match");

        var result = await service.ApproveAsync(User, id, input, version, key, ct);
        if (!result.IsSuccessful)
            return this.MapAdminError(result.Error!);

        return result.Value.Sync.IsSynced ? Ok(result.Value) : Accepted(result.Value);
    }
}
