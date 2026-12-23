using System.Globalization;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using MovieCollector.Shared.Authorization;

namespace MovieRegistry.Catalog.API.Controllers;

internal sealed class CollectorCurrentAuthorizationHandler(UserAuthorizationClient client)
    : AuthorizationHandler<FirebaseHumanCurrentRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context,
        FirebaseHumanCurrentRequirement requirement)
    {
        var action = requirement.MinimumRole switch
        {
            AppRoles.Writer => AuthorizationCheckContract.CatalogWrite,
            AppRoles.User => AuthorizationCheckContract.PersonalBulk,
            _ => null
        };
        if (action is null || context.Resource is not HttpContext http ||
            context.User.Identities.ToArray() is not [var identity] || !identity.IsAuthenticated ||
            identity.AuthenticationType != FirebaseHumanDefaults.AuthenticationScheme ||
            !requirement.AllowsRole(identity.FindFirst("role")?.Value) ||
            !Guid.TryParse(identity.FindFirst("app_user_id")?.Value, out var appUserId) || appUserId == Guid.Empty ||
            !long.TryParse(identity.FindFirst("claims_version")?.Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out var version) || version is < 1 or > AuthorizationCheckContract.MaximumVersion)
            return;

        // 認証済みリクエストの元の ID トークンを専用クライアントで転送する。
        var header = http.Request.Headers.Authorization;
        if (header.Count != 1 || !AuthenticationHeaderValue.TryParse(header[0], out var bearer) ||
            !bearer.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(bearer.Parameter))
            return;

        var result = await client.CheckAsync(bearer.Parameter, action, http.RequestAborted);
        if (result.Status == AuthorizationCheckStatus.Allowed && result.Decision?.CurrentVersion == version)
            context.Succeed(requirement);
        else
            context.Fail(new CollectorCurrentFailureReason(this, result));
    }
}

internal sealed class CollectorCurrentFailureReason(IAuthorizationHandler handler, AuthorizationCheckResult result)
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

internal sealed class CollectorAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    /// <summary>最新権限と文書要件の認可結果を HTTP 応答に変換する。</summary>
    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy,
        PolicyAuthorizationResult result)
    {
        var failure = result.AuthorizationFailure?.FailureReasons.OfType<CollectorCurrentFailureReason>().FirstOrDefault();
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
        {
            await context.ChallengeAsync(FirebaseHumanDefaults.AuthenticationScheme);
            return;
        }

        if (!await FirebaseHumanDocumentAuthorizationResultHandler.TryHandleAsync(context, result))
            await _default.HandleAsync(next, context, policy, result);
    }
}
