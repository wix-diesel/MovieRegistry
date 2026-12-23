using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using UserManager.API.Application.Services;

namespace UserManager.API.Controllers;

/// <summary>Firebase にログインした本人の招待申請を扱う。</summary>
[ApiController]
[Authorize(Policy = FirebaseHumanDefaults.SignedInPolicy)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[HttpLogging(HttpLoggingFields.None)]
public sealed class InvitationRegistrationController(InvitationRegistrationService service) : ControllerBase
{
    /// <summary>招待を消費せず、初回設定の区分と必要な文書操作を返す。</summary>
    [HttpPost("api/v1/invitations/preview")]
    [RequestSizeLimit(8 * 1024)]
    [EnableRateLimiting("InvitationPreview")]
    public async Task<ActionResult<InvitationPreviewDto>> PreviewAsync(InvitationPreviewRequestDto input, CancellationToken ct)
    {
        var result = await service.PreviewAsync(User, ReadBearer(), input, ct);
        return result.IsSuccessful ? Ok(result.Value) : this.MapAdminError(result.Error!);
    }

    /// <summary>有効な招待と確認済みメールを照合してユーザーを登録する。</summary>
    [HttpPost("api/v1/invitations/accept")]
    [RequestSizeLimit(8 * 1024)]
    [EnableRateLimiting("InvitationRegistration")]
    public async Task<ActionResult<InvitationRegistrationDto>> AcceptAsync(InvitationAcceptDto input, CancellationToken ct)
    {
        if (Request.ReadOperationId() is not { } key)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_idempotency_key");

        var result = await service.AcceptAsync(User, ReadBearer(), input, key, ct);
        if (!result.IsSuccessful)
        {
            DocumentMonitoring.RecordSubmissionFailure("invitation", result.Error);
            return this.MapAdminError(result.Error!);
        }
        return result.Value.Status == UserStatuses.PendingApproval ? Accepted(result.Value) : Ok(result.Value);
    }

    /// <summary>本人の申請に発行された手動メール確認コードを照合する。</summary>
    [HttpPost("api/v1/invitations/{id:guid}/verify")]
    [RequestSizeLimit(8 * 1024)]
    [EnableRateLimiting("InvitationRegistration")]
    public async Task<ActionResult<InvitationRegistrationDto>> VerifyAsync(Guid id, InvitationVerifyDto input,
        CancellationToken ct)
    {
        if (Request.ReadOperationId() is not { } key)
            return this.AdminProblem(StatusCodes.Status400BadRequest, "invalid_idempotency_key");

        var result = await service.VerifyAsync(User, ReadBearer(), id, input, key, ct);
        return result.IsSuccessful ? Ok(result.Value) : this.MapAdminError(result.Error!);
    }

    /// <summary>認証された UID に結び付く申請または登録状態を返す。</summary>
    [HttpGet("api/v1/users/me/registration")]
    public async Task<ActionResult<InvitationRegistrationDto>> GetAsync(CancellationToken ct)
    {
        var result = await service.GetAsync(User, ReadBearer(), ct);
        return result.IsSuccessful ? Ok(result.Value) : this.MapAdminError(result.Error!);
    }

    private string? ReadBearer()
    {
        var header = Request.Headers.Authorization;
        return header.Count == 1 && AuthenticationHeaderValue.TryParse(header[0], out var bearer) &&
            string.Equals(bearer.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) ? bearer.Parameter : null;
    }
}
