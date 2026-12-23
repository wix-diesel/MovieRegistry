using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using MovieCollector.Shared.Authorization;
using static MovieCollector.Shared.Authorization.AuthorizationCheckContract;

namespace Microsoft.Extensions.Hosting;

/// <summary>文書要件の未達を HTTP 応答に反映し、ほかの結果は標準の認可処理に渡す。</summary>
public sealed class FirebaseHumanDocumentAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    /// <summary>保護対象に対する認可結果を処理する。</summary>
    public async Task HandleAsync(RequestDelegate next, HttpContext http, AuthorizationPolicy policy,
        PolicyAuthorizationResult result)
    {
        if (!await TryHandleAsync(http, result))
            await _default.HandleAsync(next, http, policy, result);
    }

    /// <summary>既存の認可結果ハンドラーから、文書要件だけが未達の応答を処理する。</summary>
    public static async Task<bool> TryHandleAsync(HttpContext http, PolicyAuthorizationResult result)
    {
        if (!result.Forbidden || result.AuthorizationFailure is not { FailCalled: false } failure ||
            !failure.FailedRequirements.Any() ||
            failure.FailedRequirements.Any(requirement => requirement is not FirebaseHumanDocumentRequirement))
            return false;

        return await TryHandleStatusAsync(http, FirebaseHumanDocumentHandler.GetDecision(http));
    }

    /// <summary>既存の権限照会で確定した文書判定を HTTP 応答に反映する。</summary>
    public static async Task<bool> TryHandleStatusAsync(HttpContext http, DocumentAuthorizationStatus? status)
    {
        if (status == DocumentAuthorizationStatus.InvalidUserToken)
        {
            await http.ChallengeAsync(FirebaseHumanDefaults.AuthenticationScheme);
            return true;
        }

        var (statusCode, code) = status switch
        {
            DocumentAuthorizationStatus.ActionRequired => (StatusCodes.Status403Forbidden, DocumentActionRequired),
            DocumentAuthorizationStatus.Unavailable => (StatusCodes.Status503ServiceUnavailable, DocumentsUnavailable),
            _ => (0, null)
        };
        if (code is null)
            return false;

        http.Response.Headers.CacheControl = "no-store";
        if (statusCode == StatusCodes.Status503ServiceUnavailable)
            http.Response.Headers.RetryAfter = "60";
        await Results.Problem(statusCode: statusCode,
            extensions: new Dictionary<string, object?> { ["code"] = code }).ExecuteAsync(http);
        return true;
    }
}
