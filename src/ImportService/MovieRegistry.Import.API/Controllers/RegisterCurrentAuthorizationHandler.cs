using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using MovieCollector.Shared.Authorization;

namespace MovieRegistry.Import.API.Controllers;

internal sealed class RegisterCurrentAuthorizationHandler(UserAuthorizationClient client)
    : AuthorizationHandler<FirebaseHumanCurrentRequirement>
{
    /// <inheritdoc />
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context,
        FirebaseHumanCurrentRequirement requirement)
    {
        if (requirement.MinimumRole is not (AppRoles.Writer or AppRoles.Admin) ||
            context.Resource is not HttpContext http ||
            RegisterAuthorization.GetRequester(context.User)?.ClaimsVersion is not long version ||
            !requirement.AllowsRole(context.User.FindFirst("role")?.Value))
            return;

        var header = http.Request.Headers.Authorization;
        if (header.Count != 1 || !AuthenticationHeaderValue.TryParse(header[0], out var bearer) ||
            !bearer.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(bearer.Parameter))
            return;

        // 利用者の現在のロールとの一致も UserManager が照合する。
        var result = await client.CheckAsync(bearer.Parameter, AuthorizationCheckContract.ImportSubmit, http.RequestAborted);
        if (result.Status == AuthorizationCheckStatus.Allowed && result.Decision?.CurrentVersion == version)
            context.Succeed(requirement);
        else
            context.Fail(new RegisterAuthorizationFailure(this, result));
    }
}

internal sealed class RegisterAuthorizationFailure(IAuthorizationHandler handler, AuthorizationCheckResult result)
    : AuthorizationFailureReason(handler, "最新権限を確認できませんでした。")
{
    internal AuthorizationCheckStatus Status { get; } = result.Status;

    internal DocumentAuthorizationStatus? DocumentStatus { get; } = result switch
    {
        { Status: AuthorizationCheckStatus.Forbidden, Decision.Reason: AuthorizationCheckContract.DocumentActionRequired }
            => DocumentAuthorizationStatus.ActionRequired,
        { Status: AuthorizationCheckStatus.Unavailable, ProblemCode: AuthorizationCheckContract.DocumentsUnavailable }
            => DocumentAuthorizationStatus.Unavailable,
        _ => null
    };
}

internal sealed class RegisterAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    /// <inheritdoc />
    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy,
        PolicyAuthorizationResult result)
    {
        var failure = result.AuthorizationFailure?.FailureReasons.OfType<RegisterAuthorizationFailure>().FirstOrDefault();
        if (result.Forbidden && failure?.DocumentStatus is { } documentStatus &&
            await FirebaseHumanDocumentAuthorizationResultHandler.TryHandleStatusAsync(context, documentStatus))
            return;

        if (result.Forbidden && failure?.Status == AuthorizationCheckStatus.Unavailable)
        {
            context.Response.Headers.RetryAfter = "60";
            await Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                extensions: new Dictionary<string, object?> { ["code"] = AuthorizationCheckContract.Unavailable })
                .ExecuteAsync(context);
            return;
        }

        if (result.Forbidden && failure?.Status == AuthorizationCheckStatus.InvalidUserToken)
            await context.ChallengeAsync(FirebaseHumanDefaults.AuthenticationScheme);
        else
            await _default.HandleAsync(next, context, policy, result);
    }
}
