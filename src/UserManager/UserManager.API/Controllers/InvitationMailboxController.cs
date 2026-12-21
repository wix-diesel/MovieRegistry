using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Mvc;
using UserManager.API.Application.Services;
using UserManager.API.Infrastructure.Authorization;

namespace UserManager.API.Controllers;

/// <summary>最新の管理者権限で、手動送付用のメール確認コードを発行する。</summary>
[ApiController]
[Route("api/v1/admin/invitations/{id:guid}/mailbox-challenge")]
[Authorize(Policy = FirebaseCurrentAuthorizationExtensions.InvitationAdminCurrentPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[HttpLogging(HttpLoggingFields.None)]
public sealed class InvitationMailboxController(FirebaseAdminInvitationService service) : ControllerBase
{
    /// <summary>指定した版の申請に手動メール確認コードを発行する。</summary>
    [HttpPost]
    public async Task<ActionResult<InvitationMailboxChallengeDto>> IssueAsync(Guid id, CancellationToken ct)
    {
        if (Request.ReadOperationId() is not { } key)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_idempotency_key");
        if (Request.ReadIfMatch() is not { } version)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_if_match");

        var result = await service.IssueMailboxChallengeAsync(User, id, version, key, ct);
        return result.IsSuccessful ? Ok(result.Value) : this.MapAdminError(result.Error!);
    }
}
