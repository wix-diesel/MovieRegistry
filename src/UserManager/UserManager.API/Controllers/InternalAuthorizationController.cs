using System.Text.Json;
using System.Text.Json.Serialization;
using DotNext;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpLogging;
using Microsoft.AspNetCore.Mvc;
using MovieCollector.Shared.Authorization;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Services;
using static MovieCollector.Shared.Authorization.AuthorizationCheckContract;

namespace UserManager.API.Controllers;

/// <summary>サービス専用の最新権限照会。</summary>
[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[Route(AuthorizationCheckContract.Route)]
[HttpLogging(HttpLoggingFields.None)]
[RequestSizeLimit(MaximumBodyBytes)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class InternalAuthorizationController(InternalAuthorizationService service) : ControllerBase
{
    private static readonly JsonSerializerOptions RequestJson = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false,
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        MaxDepth = 4
    };

    /// <summary>転送された Firebase ID トークンの現在の権限を判定する。</summary>
    [HttpPost("check")]
    [Authorize(Policy = EntraM2MDefaults.AccessCheckPolicy)]
    public Task<IActionResult> Check() => EvaluateAsync<AuthorizationCheckRequest, AuthorizationCheckDecision>(
        request => request.Action is CatalogWrite or PersonalBulk or ImportSubmit, service.CheckAsync);

    /// <summary>Register の保存済み人間タスクの実行権限を判定する。</summary>
    [HttpPost("check-task")]
    [Authorize(Policy = EntraM2MDefaults.TaskAccessCheckPolicy)]
    public Task<IActionResult> CheckTask() => EvaluateAsync<TaskAuthorizationCheckRequest, AuthorizationCheckDecision>(
        request => request.Action == ImportExecute && request.TaskId != Guid.Empty &&
            request.ActorId != Guid.Empty && request.Version is > 0 and <= MaximumVersion, service.CheckTaskAsync);

    /// <summary>転送された Firebase ID トークンの本人について、文書対応の要否を判定する。</summary>
    [HttpPost(CheckDocumentsPath)]
    [Authorize(Policy = EntraM2MDefaults.AccessCheckPolicy)]
    public Task<IActionResult> CheckDocuments() => EvaluateAsync<DocumentAuthorizationCheckRequest, DocumentAuthorizationCheckDecision>(
        request => !string.IsNullOrWhiteSpace(request.UserToken), service.CheckDocumentsAsync, DocumentsUnavailable);

    /// <summary>Catalog から転送された本人の有効な相互フレンドを照会する。</summary>
    [HttpPost("friends")]
    [Authorize(Policy = EntraM2MDefaults.AccessCheckPolicy)]
    public async Task<IActionResult> Friends([FromServices] IConfiguration configuration,
        [FromServices] FriendService friends)
    {
        if (!configuration.GetValue<bool>("Friends:Enabled"))
            return NotFound();
        if (!Guid.TryParse(configuration["Friends:CatalogClientId"], out var catalog) || catalog == Guid.Empty ||
            !Guid.TryParse(User.Identity?.Name, out var caller) || caller != catalog)
            return StatusCode(StatusCodes.Status403Forbidden);

        return await EvaluateAsync<AuthorizationCheckRequest, FriendIdentity[]>(
            request => request.Action == "friends.read", async (request, ct) =>
            {
                var actor = await service.ResolveForwardedAsync(request.UserToken, AppRoles.User, ct);
                return actor.IsSuccessful
                    ? await friends.ListAsync(actor.Value.UserId, ct)
                    : Result.FromException<FriendIdentity[]>(actor.Error!);
            });
    }

    private async Task<IActionResult> EvaluateAsync<T, TResponse>(Func<T, bool> valid,
        Func<T, CancellationToken, Task<Result<TResponse>>> evaluate, string unavailableCode = Unavailable) where T : class
    {
        if (Request.ContentLength > MaximumBodyBytes)
            return Failure(StatusCodes.Status413PayloadTooLarge, "body_too_large");
        if (!Request.HasJsonContentType())
            return Failure(StatusCodes.Status415UnsupportedMediaType, "unsupported_media_type");

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
        budget.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            // MVC の入力エラーに本文の一部が含まれないよう、固定上限で UTF-8 JSON を読む。
            var body = new byte[MaximumBodyBytes + 1];
            var length = await Request.Body.ReadAtLeastAsync(body, body.Length, throwOnEndOfStream: false,
                cancellationToken: budget.Token);
            if (length > MaximumBodyBytes)
                return Failure(StatusCodes.Status413PayloadTooLarge, "body_too_large");

            var request = JsonSerializer.Deserialize<T>(body.AsSpan(0, length), RequestJson);
            if (request is null || !valid(request))
                return Failure(StatusCodes.Status400BadRequest, "invalid_input");

            var result = await evaluate(request, budget.Token);
            HttpContext.RequestAborted.ThrowIfCancellationRequested();
            if (result.Error is CurrentUserAuthorizationException { Failure: CurrentUserAuthorizationFailure.DocumentsUnavailable })
                return UnavailableResult(DocumentsUnavailable);
            budget.Token.ThrowIfCancellationRequested();
            if (result.IsSuccessful)
                return Ok(result.Value);
            if (result.Error is CurrentUserAuthorizationException { Failure: CurrentUserAuthorizationFailure.Unauthenticated })
                return Failure(StatusCodes.Status401Unauthorized, InvalidUserToken);
            if (result.Error is CurrentUserAuthorizationException { Failure: CurrentUserAuthorizationFailure.Forbidden })
                return Failure(StatusCodes.Status403Forbidden, Denied);
            return UnavailableResult(unavailableCode);
        }
        catch (JsonException)
        {
            return Failure(StatusCodes.Status400BadRequest, "invalid_input");
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return Failure(StatusCodes.Status413PayloadTooLarge, "body_too_large");
        }
        catch (OperationCanceledException) when (!HttpContext.RequestAborted.IsCancellationRequested)
        {
            return UnavailableResult(unavailableCode);
        }
    }

    private ObjectResult UnavailableResult(string code)
    {
        Response.Headers.RetryAfter = "60";
        return Failure(StatusCodes.Status503ServiceUnavailable, code);
    }

    private ObjectResult Failure(int status, string code) =>
        Problem(statusCode: status, extensions: new Dictionary<string, object?>
        {
            ["code"] = code
        });
}
