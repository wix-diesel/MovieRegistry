using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using MovieCollector.Shared.Authorization;

namespace Microsoft.Extensions.Hosting;

/// <summary>施行済みの規約とプライバシーポリシーへの対応を要求する。</summary>
/// <remarks>ポリシーに追加し、応答の変換には <see cref="FirebaseHumanDocumentAuthorizationResultHandler"/> を使う。</remarks>
public sealed record FirebaseHumanDocumentRequirement : IAuthorizationRequirement;

internal sealed class FirebaseHumanDocumentHandler : AuthorizationHandler<FirebaseHumanDocumentRequirement>
{
    private static readonly object DecisionKey = new();

    /// <summary>本人の文書対応を確認し、要求内で照会結果を共有する。</summary>
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context,
        FirebaseHumanDocumentRequirement requirement)
    {
        if (context.HasFailed || context.Resource is not HttpContext http ||
            context.User.Identities.ToArray() is not [var identity] || !identity.IsAuthenticated ||
            identity.AuthenticationType != FirebaseHumanDefaults.AuthenticationScheme ||
            GetBearerToken(http) is not { } token)
            return;

        var items = http.Items;
        RequestDecision decision;
        lock (items)
        {
            if (items.TryGetValue(DecisionKey, out var existing) && existing is RequestDecision cached && cached.UserToken == token)
                decision = cached;
            else
                items[DecisionKey] = decision = new(token, () => http.RequestServices.GetService<IFirebaseHumanDocumentChecker>()
                    ?.CheckDocumentsAsync(token, http.RequestAborted)
                    ?? Task.FromResult(DocumentAuthorizationStatus.Unavailable));
        }

        // 他の認可要件も失敗した場合は、通常の認可結果を優先できるよう未達のまま残す。
        if (await decision.Result.Value == DocumentAuthorizationStatus.Allowed)
            context.Succeed(requirement);
    }

    internal static DocumentAuthorizationStatus? GetDecision(HttpContext http)
    {
        if (GetBearerToken(http) is not { } token)
            return null;

        var items = http.Items;
        lock (items)
        {
            return items.TryGetValue(DecisionKey, out var value) &&
                value is RequestDecision { Result.IsValueCreated: true } decision && decision.UserToken == token &&
                decision.Result.Value.IsCompletedSuccessfully ? decision.Result.Value.Result : null;
        }
    }

    private static string? GetBearerToken(HttpContext http)
    {
        var header = http.Request.Headers.Authorization;
        return header.Count == 1 && AuthenticationHeaderValue.TryParse(header[0], out var bearer) &&
            bearer.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(bearer.Parameter) ? bearer.Parameter : null;
    }

    private sealed class RequestDecision(string userToken, Func<Task<DocumentAuthorizationStatus>> check)
    {
        internal string UserToken { get; } = userToken;
        internal Lazy<Task<DocumentAuthorizationStatus>> Result { get; } = new(check);
    }
}
