using System.Security.Claims;
using DotNext;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using MovieCollector.Shared.Authorization;
using UserManager.API.Application.Errors;
using static MovieCollector.Shared.Authorization.AuthorizationCheckContract;

namespace UserManager.API.Application.Services;

/// <summary>サービスから転送されたユーザーまたは保存済みタスクの現在の権限を照合する。</summary>
public sealed class InternalAuthorizationService(
    CurrentUserResolver resolver,
    DocumentStatusService documents,
    LocalDocumentAuthorization localDocuments,
    IOptionsMonitor<JwtBearerOptions> authentication,
    ILogger<InternalAuthorizationService> logger)
{
    internal async Task<Result<AuthorizationCheckDecision>> CheckAsync(AuthorizationCheckRequest request, CancellationToken ct)
    {
        var minimumRole = request.Action == PersonalBulk ? AppRoles.User : AppRoles.Writer;
        var actor = await ResolveForwardedAsync(request.UserToken, minimumRole, ct);
        if (!actor.IsSuccessful)
            return Finish(request.Action, actor);

        DocumentAuthorizationStatus status;
        try
        {
            status = await localDocuments.CheckUserAsync(actor.Value.UserId, ct);
            ct.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            status = DocumentAuthorizationStatus.Unavailable;
        }
        return Finish(request.Action, actor, status);
    }

    internal async Task<Result<CurrentUserResolver.FirebaseActor>> ResolveForwardedAsync(
        string userToken, string minimumRole, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userToken))
            return Failure(CurrentUserAuthorizationFailure.Unauthenticated);

        var validated = await authentication.ValidateForwardedFirebaseTokenAsync(userToken, ct);
        if (!validated.IsValid)
            return Failure(validated.FirebaseSigningKeysAreUnavailable()
                ? CurrentUserAuthorizationFailure.Unavailable : CurrentUserAuthorizationFailure.Unauthenticated);

        return await resolver.ResolveActorAsync(new ClaimsPrincipal(validated.ClaimsIdentity), userToken,
            new FirebaseHumanCurrentRequirement(minimumRole), ct);
    }

    internal async Task<Result<AuthorizationCheckDecision>> CheckTaskAsync(TaskAuthorizationCheckRequest request, CancellationToken ct)
    {
        var issuer = authentication.Get(FirebaseHumanDefaults.AuthenticationScheme).TokenValidationParameters.ValidIssuer!;
        var result = await resolver.ResolveTaskActorAsync(request.ActorId, request.Version, issuer, ct);
        return Finish(ImportExecute, result);
    }

    internal async Task<Result<DocumentAuthorizationCheckDecision>> CheckDocumentsAsync(
        DocumentAuthorizationCheckRequest request, CancellationToken ct)
    {
        var actor = await ResolveForwardedAsync(request.UserToken, AppRoles.User, ct);
        if (!actor.IsSuccessful)
            return Result.FromException<DocumentAuthorizationCheckDecision>(actor.Error!);

        var status = await documents.CheckAuthorizationAsync(actor.Value.UserId, ct);
        if (status == DocumentAuthorizationStatus.Unavailable)
            return Result.FromException<DocumentAuthorizationCheckDecision>(
                new CurrentUserAuthorizationException(CurrentUserAuthorizationFailure.Unavailable));

        var allowed = status == DocumentAuthorizationStatus.Allowed;
        return Result.FromValue(new DocumentAuthorizationCheckDecision(allowed, allowed ? Allowed : DocumentActionRequired));
    }

    private Result<AuthorizationCheckDecision> Finish(string action, Result<CurrentUserResolver.FirebaseActor> result,
        DocumentAuthorizationStatus documentStatus = DocumentAuthorizationStatus.Allowed)
    {
        var decisionId = Guid.NewGuid();
        var failure = (result.Error as CurrentUserAuthorizationException)?.Failure;
        var reason = result.IsSuccessful ? documentStatus switch
        {
            DocumentAuthorizationStatus.Allowed => Allowed,
            DocumentAuthorizationStatus.ActionRequired => DocumentActionRequired,
            _ => DocumentsUnavailable
        } : failure switch
        {
            CurrentUserAuthorizationFailure.Forbidden => Denied,
            CurrentUserAuthorizationFailure.Unauthenticated => InvalidUserToken,
            _ => Unavailable
        };
        logger.LogInformation("最新権限照会。Action={Action} Reason={Reason} DecisionId={DecisionId}",
            action, reason, decisionId);

        if (reason is Allowed or Denied or DocumentActionRequired)
            return Result.FromValue(new AuthorizationCheckDecision(reason == Allowed, reason,
                reason == Allowed ? result.Value.Version : null, decisionId));
        return Result.FromException<AuthorizationCheckDecision>(new CurrentUserAuthorizationException(
            reason == DocumentsUnavailable ? CurrentUserAuthorizationFailure.DocumentsUnavailable :
            failure ?? CurrentUserAuthorizationFailure.Unavailable));
    }

    private static Result<CurrentUserResolver.FirebaseActor> Failure(CurrentUserAuthorizationFailure failure) =>
        Result.FromException<CurrentUserResolver.FirebaseActor>(new CurrentUserAuthorizationException(failure));
}
