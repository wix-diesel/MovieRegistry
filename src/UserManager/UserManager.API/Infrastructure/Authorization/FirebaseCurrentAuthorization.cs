using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Mvc.Controllers;
using MovieCollector.Shared.Authorization;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Services;
using UserManager.API.Controllers;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Infrastructure.Authorization;

/// <summary>UserManager の Firebase 最新権限を明示的に登録する。</summary>
public static class FirebaseCurrentAuthorizationExtensions
{
    internal const string InvitationCurrentPolicy = "InvitationCurrent";
    internal const string InvitationAdminCurrentPolicy = "InvitationAdminCurrent";

    /// <summary>FirebaseHuman の検証、最新権限の確認、ローカルの文書要件を登録する。</summary>
    public static IServiceCollection AddFirebaseCurrentAuthorization(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<ICurrentUserStateReader, CurrentUserCosmosStateReader>();
        services.AddScoped(sp => new CurrentUserResolver(
            sp.GetRequiredService<ICurrentUserStateReader>(), sp.GetService<IFirebaseUserAdmin>()));
        // 停止・失効・権限不足を先に確定し、拒否した要求では文書を照会しない。
        services.AddScoped<IAuthorizationHandler, FirebaseCurrentAuthorizationHandler>();
        services.AddFirebaseHumanAuthentication(configuration);
        services.AddHttpContextAccessor();
        services.AddScoped<LocalDocumentAuthorization>();
        services.AddScoped<IFirebaseHumanDocumentChecker>(sp => sp.GetRequiredService<LocalDocumentAuthorization>());
        services.AddAuthorization(options =>
        {
            options.AddPolicy(InvitationCurrentPolicy, options.GetPolicy(FirebaseHumanDefaults.CurrentPolicy)!);
            options.AddPolicy(InvitationAdminCurrentPolicy, options.GetPolicy(FirebaseHumanDefaults.AdminCurrentPolicy)!);

            foreach (var name in new[]
            {
                FirebaseHumanDefaults.ReaderPolicy, FirebaseHumanDefaults.PersonalWritePolicy,
                FirebaseHumanDefaults.CurrentPolicy, FirebaseHumanDefaults.WriterCurrentPolicy, FirebaseHumanDefaults.AdminCurrentPolicy
            })
            {
                options.AddPolicy(name, new AuthorizationPolicyBuilder(options.GetPolicy(name)!)
                    .AddRequirements(new FirebaseHumanDocumentRequirement()).Build());
            }
        });
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, FirebaseCurrentAuthorizationResultHandler>();
        return services;
    }
}

internal sealed class FirebaseCurrentAuthorizationHandler(CurrentUserResolver resolver)
    : AuthorizationHandler<FirebaseHumanCurrentRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, FirebaseHumanCurrentRequirement requirement)
    {
        if (context.Resource is not HttpContext http || context.User.Identity?.IsAuthenticated != true)
            return;

        // FirebaseHuman が認証したリクエストの元 Bearer を、失効照会のためだけに渡す。
        var header = http.Request.Headers.Authorization;
        var token = header.Count == 1 && AuthenticationHeaderValue.TryParse(header[0], out var bearer) &&
            string.Equals(bearer.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase) ? bearer.Parameter : null;
        var result = await resolver.ResolveAsync(context.User, token, requirement, http.RequestAborted);
        if (result.IsSuccessful)
            context.Succeed(requirement);
        else
            context.Fail(new FirebaseCurrentFailureReason(this, ((CurrentUserAuthorizationException)result.Error!).Failure));
    }
}

internal sealed class FirebaseCurrentFailureReason(IAuthorizationHandler handler, CurrentUserAuthorizationFailure failure)
    : AuthorizationFailureReason(handler, "現在のユーザー権限を確認できませんでした。")
{
    internal CurrentUserAuthorizationFailure Failure { get; } = failure;
}

internal sealed class FirebaseCurrentAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _default = new();

    /// <summary>最新照会の障害と失効を HTTP ステータスに変換する。</summary>
    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy,
        PolicyAuthorizationResult result)
    {
        var failures = result.AuthorizationFailure?.FailureReasons.OfType<FirebaseCurrentFailureReason>();
        if (result.Forbidden && failures?.Any(reason => reason.Failure == CurrentUserAuthorizationFailure.Unavailable) == true)
        {
            context.Response.Headers.RetryAfter = "60";
            await WriteProblemAsync(context, StatusCodes.Status503ServiceUnavailable, "authorization_unavailable");
            return;
        }

        if (result.Forbidden && failures?.Any(reason => reason.Failure == CurrentUserAuthorizationFailure.Unauthenticated) == true)
            await context.ChallengeAsync(FirebaseHumanDefaults.AuthenticationScheme);
        else if (await FirebaseHumanDocumentAuthorizationResultHandler.TryHandleAsync(context, result))
            return;
        else
            await _default.HandleAsync(next, context, policy, result);

        if (result.Succeeded || context.Response.HasStarted)
            return;

        var applicant = context.GetEndpoint()?.Metadata.GetMetadata<ControllerActionDescriptor>()
            ?.ControllerTypeInfo.AsType() == typeof(InvitationRegistrationController);
        if (!applicant && !policy.Requirements.OfType<FirebaseHumanCurrentRequirement>().Any(requirement => requirement.MinimumRole == AppRoles.Admin))
            return;

        var code = context.Response.StatusCode switch
        {
            StatusCodes.Status401Unauthorized => "authentication_required",
            StatusCodes.Status403Forbidden => applicant ? "invitation_forbidden" : "admin_required",
            StatusCodes.Status503ServiceUnavailable => "authorization_unavailable",
            _ => null
        };
        if (code is not null)
            await WriteProblemAsync(context, context.Response.StatusCode, code);
    }

    private static Task WriteProblemAsync(HttpContext context, int statusCode, string code) =>
        Results.Problem(statusCode: statusCode, extensions: new Dictionary<string, object?>
        {
            ["code"] = code,
            ["traceId"] = context.TraceIdentifier
        }).ExecuteAsync(context);
}
