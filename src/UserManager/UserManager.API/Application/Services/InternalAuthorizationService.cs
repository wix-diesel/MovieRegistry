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
    IOptionsMonitor<JwtBearerOptions> authentication,
    ILogger<InternalAuthorizationService> logger)
{
    internal async Task<Result<AuthorizationCheckDecision>> CheckAsync(AuthorizationCheckRequest request, CancellationToken ct)
    {
        var minimumRole = request.Action == PersonalBulk ? AppRoles.User : AppRoles.Writer;
        return Finish(request.Action, await ResolveForwardedAsync(request.UserToken, minimumRole, ct));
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

        var status = await documents.GetAsync(actor.Value.UserId, ct);
        if (!status.IsSuccessful ||
            status.Value.Terms.Status == DocumentActionStatus.Unavailable ||
            status.Value.Privacy.Status == DocumentActionStatus.Unavailable)
            return Result.FromException<DocumentAuthorizationCheckDecision>(
                new CurrentUserAuthorizationException(CurrentUserAuthorizationFailure.Unavailable));

        var allowed = status.Value.Terms.Status == DocumentActionStatus.NotRequired &&
            status.Value.Privacy.Status == DocumentActionStatus.NotRequired;
        return Result.FromValue(new DocumentAuthorizationCheckDecision(allowed, allowed ? Allowed : DocumentActionRequired));
    }

    private Result<AuthorizationCheckDecision> Finish(string action, Result<CurrentUserResolver.FirebaseActor> result)
    {
        var decisionId = Guid.NewGuid();
        var failure = (result.Error as CurrentUserAuthorizationException)?.Failure;
        var reason = result.IsSuccessful ? Allowed : failure switch
        {
            CurrentUserAuthorizationFailure.Forbidden => Denied,
            CurrentUserAuthorizationFailure.Unauthenticated => InvalidUserToken,
            _ => Unavailable
        };
        logger.LogInformation("最新権限照会。Action={Action} Reason={Reason} DecisionId={DecisionId}",
            action, reason, decisionId);

        return reason is Allowed or Denied
            ? Result.FromValue(new AuthorizationCheckDecision(result.IsSuccessful, reason,
                result.IsSuccessful ? result.Value.Version : null, decisionId))
            : Result.FromException<AuthorizationCheckDecision>(new CurrentUserAuthorizationException(
                failure ?? CurrentUserAuthorizationFailure.Unavailable));
    }

    private static Result<CurrentUserResolver.FirebaseActor> Failure(CurrentUserAuthorizationFailure failure) =>
        Result.FromException<CurrentUserResolver.FirebaseActor>(new CurrentUserAuthorizationException(failure));
}
