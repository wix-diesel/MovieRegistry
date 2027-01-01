using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using DotNext;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MovieCollector.Shared.Authorization;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Interfaces;
using UserManager.API.Application.Services;
using UserManager.API.Infrastructure.Validation;
using static MovieCollector.Shared.Authorization.AuthorizationCheckContract;

namespace UserManager.API.Controllers;

/// <summary>
/// ユーザーに対する HTTP エンドポイントを提供するコントローラ。
/// </summary>
[Route("api/v1/users")]
[ApiController]
public class UsersController : ControllerBase
{
    private readonly IUserService _userService;
    private readonly IThumbnailStorageService _thumbnailStorage;
    private readonly ILogger<UsersController> _logger;

    private const long MaxFileSizeBytes = 5 * 1024 * 1024;

    /// <summary>プロフィールとサムネイルを取得・更新する依存関係を受け取る。</summary>
    public UsersController(IUserService userService, IThumbnailStorageService thumbnailStorage, ILogger<UsersController> logger)
    {
        _userService = userService;
        _thumbnailStorage = thumbnailStorage;
        _logger = logger;
    }

    /// <summary>
    /// 認証済みユーザーの情報を取得します。
    /// 登録済みの場合は 200 OK、未登録の場合は 404 Not Found を返します。
    /// Firebase モードで照合できない場合は 503 Service Unavailable を返します。
    /// </summary>
    [Authorize(Policy = FirebaseHumanDefaults.SignedInPolicy)]
    [HttpGet("me", Name = nameof(GetCurrentUserAsync))]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<UserDto>> GetCurrentUserAsync(CancellationToken ct = default)
    {
        return FirebaseIdentity is { } firebase
            ? FirebaseProfileResponse(await _userService.GetFirebaseProfileAsync(firebase, recordLogin: true, ct),
                StatusCodes.Status404NotFound, "profile_not_found")
            : Unauthorized();
    }

    /// <summary>認証済みの本人について、現行文書と必要な対応を返す。</summary>
    [Authorize(Policy = FirebaseHumanDefaults.SignedInPolicy)]
    [HttpGet("me/documents")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<UserDocumentStatusDto>> GetCurrentUserDocumentsAsync(
        [FromServices] DocumentStatusService service, CancellationToken ct)
    {
        var identity = FirebaseIdentity;
        var issuer = identity?.FindFirst("iss")?.Value;
        var uid = identity?.FindFirst("sub")?.Value;
        if (string.IsNullOrEmpty(issuer) || string.IsNullOrEmpty(uid))
            return Unauthorized();

        var result = await service.GetForUserAsync(issuer, uid, ct);
        if (!result.IsSuccessful)
        {
            _logger.LogWarning("本人の文書対応状況の取得に失敗しました。");
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return result.Value is { } status ? Ok(status) : NotFound();
    }

    /// <summary>登録済みの本人が送信した同意・確認を一括で記録する。</summary>
    [Authorize(Policy = FirebaseHumanDefaults.SignedInPolicy)]
    [HttpPost("me/document-actions")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<DocumentActionsResponseDto>> RecordCurrentUserDocumentActionsAsync(
        [FromBody] DocumentActionsRequestDto input, [FromServices] DocumentActionService service, CancellationToken ct)
    {
        var identity = FirebaseIdentity;
        var issuer = identity?.FindFirst("iss")?.Value;
        var uid = identity?.FindFirst("sub")?.Value;
        if (string.IsNullOrEmpty(issuer) || string.IsNullOrEmpty(uid) ||
            !long.TryParse(identity?.FindFirst("auth_time")?.Value, out var authTime) || authTime is < 0 or > 253_402_300_799)
            return Unauthorized();

        var result = await service.RecordForUserAsync(issuer, uid, DateTimeOffset.FromUnixTimeSeconds(authTime).UtcDateTime,
            input.Actions, ct);
        if (result.IsSuccessful)
            return Ok(result.Value);

        DocumentMonitoring.RecordSubmissionFailure("reconfirmation", result.Error);
        if (result.Error is FirebaseAdminUserError error)
            return this.MapAdminError(error);

        _logger.LogWarning("本人の文書操作の記録に失敗しました。");
        return this.AdminProblem(StatusCodes.Status503ServiceUnavailable, "document_actions_unavailable");
    }

    /// <summary>
    /// 既登録ユーザーにはプロフィールを返します。新規の利用者には招待が必要です。
    /// </summary>
    [Authorize(Policy = FirebaseHumanDefaults.SignedInPolicy)]
    [HttpPost]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<UserDto>> RegisterAsync(CancellationToken ct = default)
    {
        return FirebaseIdentity is { } firebase
            ? FirebaseProfileResponse(await _userService.GetFirebaseProfileAsync(firebase, recordLogin: false, ct),
                StatusCodes.Status403Forbidden, "invitation_required")
            : Unauthorized();
    }

    /// <summary>
    /// 認証済みユーザーのニックネームとメールアドレスを更新します。
    /// </summary>
    [Authorize(Policy = FirebaseHumanDefaults.CurrentPolicy)]
    [HttpPut("me")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<UserDto>> UpdateCurrentUserAsync([FromBody] UserUpdateDto dto, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(dto.UserName))
        {
            return BadRequest("ユーザー名を入力してください。");
        }
        if (dto.UserName.Length > 100)
        {
            return BadRequest("ユーザー名は100文字以内で入力してください。");
        }
        if (string.IsNullOrWhiteSpace(dto.Email))
        {
            return BadRequest("メールアドレスを入力してください。");
        }

        if (FirebaseIdentity is not { } firebase)
            return Unauthorized();
        if (dto.Email.Length > 256 || !new EmailAddressAttribute().IsValid(dto.Email))
            return ProfileProblem(StatusCodes.Status400BadRequest, "invalid_contact_email");

        var ifMatch = Request.Headers.TryGetValue("If-Match", out var tags) ? tags.ToString() : null;
        return FirebaseProfileResponse(await _userService.UpdateFirebaseProfileAsync(firebase, dto, ifMatch, ct),
            StatusCodes.Status403Forbidden, "profile_write_forbidden");
    }

    /// <summary>
    /// 認証済みユーザーのサムネイル画像をアップロードします。
    /// 成功時は更新後の UserDto を返します。
    /// </summary>
    [Authorize(Policy = FirebaseHumanDefaults.CurrentPolicy)]
    [HttpPost("me/thumbnail")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<ActionResult<UserDto>> UploadThumbnailAsync(IFormFile? thumbnail, CancellationToken ct = default)
    {
        if (thumbnail == null || thumbnail.Length == 0)
        {
            return BadRequest("ファイルが選択されていません。");
        }

        if (thumbnail.Length > MaxFileSizeBytes)
        {
            return ProfileProblem(StatusCodes.Status413PayloadTooLarge, "thumbnail_too_large");
        }

        using var stream = thumbnail.OpenReadStream();
        var contentType = MagicByteValidator.DetectContentType(stream);
        if (contentType == null)
        {
            return BadRequest("対応していないファイル形式です。jpeg/png/bmp/webp のみアップロード可能です。");
        }

        return FirebaseIdentity is { } firebase
            ? FirebaseProfileResponse(await _userService.UploadFirebaseThumbnailAsync(firebase, stream, contentType, ct),
                StatusCodes.Status403Forbidden, "profile_write_forbidden")
            : Unauthorized();
    }

    /// <summary>
    /// 指定ユーザーのサムネイル画像をプロキシ配信します。
    /// </summary>
    [HttpGet("{userId:guid}/thumbnail")]
    [AllowAnonymous]
    public async Task<ActionResult<UserDto>> GetThumbnailAsync(Guid userId, CancellationToken ct = default)
    {
        // ルートの userId は内部 UserId（サムネイル URL に埋め込まれた値）
        var userResult = await _userService.GetByIdAsync(userId).ConfigureAwait(false);
        if (!userResult.IsSuccessful)
        {
            _logger.LogError(userResult.Error, "サムネイル取得時のユーザー確認でエラーが発生しました。UserId={UserId}", userId);
            return StatusCode(500, "サムネイルの取得中にエラーが発生しました。");
        }

        if (userResult.Value == null || userResult.Value.ThumbnailUrl == null)
        {
            return NotFound();
        }

        var blobName = userResult.Value.ThumbnailBlobName ?? $"thumbnails/{userId}";
        var download = await _thumbnailStorage.DownloadAsync(blobName, ct).ConfigureAwait(false);
        if (download == null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "public, max-age=300";
        return File(download.Value.Stream, download.Value.ContentType);
    }

    private ClaimsIdentity? FirebaseIdentity => User.Identities.SingleOrDefault(identity =>
        identity.IsAuthenticated && identity.AuthenticationType == FirebaseHumanDefaults.AuthenticationScheme);

    private ActionResult<UserDto> FirebaseProfileResponse(Result<UserDto?> result, int missingStatus, string missingCode)
    {
        if (!result.IsSuccessful)
            return result.Error switch
            {
                DbUpdateConcurrencyException => ProfileProblem(StatusCodes.Status412PreconditionFailed, "profile_changed"),
                ProfileContactConflictException => ProfileProblem(StatusCodes.Status409Conflict, "contact_conflict"),
                ProfileDocumentAuthorizationException { Status: DocumentAuthorizationStatus.ActionRequired } =>
                    ProfileProblem(StatusCodes.Status403Forbidden, DocumentActionRequired),
                ProfileDocumentAuthorizationException =>
                    ProfileProblem(StatusCodes.Status503ServiceUnavailable, DocumentsUnavailable),
                _ => ProfileProblem(StatusCodes.Status503ServiceUnavailable, "profile_unavailable")
            };

        if (result.Value is not { } profile)
            return ProfileProblem(missingStatus, missingCode);

        Response.Headers.ETag = profile.ETag;
        return Ok(profile);
    }

    private ActionResult ProfileProblem(int status, string code)
    {
        if (status == StatusCodes.Status503ServiceUnavailable)
            Response.Headers.RetryAfter = "60";
        return Problem(statusCode: status, extensions: new Dictionary<string, object?>
        {
            ["code"] = code
        });
    }

}
