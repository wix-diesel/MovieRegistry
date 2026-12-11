using Microsoft.AspNetCore.Authorization;

namespace Microsoft.Extensions.Hosting;

internal sealed record ApplicationPermissionRequirement(string Permission, bool RegisterOnly = false) : IAuthorizationRequirement;

internal sealed class ApplicationPermissionHandler(EntraM2MSettings settings) : AuthorizationHandler<ApplicationPermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ApplicationPermissionRequirement requirement)
    {
        var identities = context.User.Identities.ToArray();
        if (identities.Length == 1 && identities[0].IsAuthenticated &&
            identities[0].AuthenticationType == EntraM2MDefaults.AuthenticationScheme &&
            settings.PermissionClientAllowlist.TryGetValue(requirement.Permission, out var allowed) &&
            identities[0].FindAll(settings.CallerClaim).ToArray() is [var caller] &&
            Guid.TryParse(caller.Value, out var clientId) && allowed.Any(id => Guid.Parse(id) == clientId) &&
            (!requirement.RegisterOnly || settings.TaskCallerClientIds.Any(id => Guid.Parse(id) == clientId)) &&
            identities[0].HasClaim("roles", requirement.Permission))
        {
            context.Succeed(requirement);
        }
        return Task.CompletedTask;
    }
}

internal sealed record SingleAuthenticationSchemeRequirement(string Scheme) : IAuthorizationRequirement, IAuthorizationHandler
{
    /// <summary>複数ポリシーや複数 identity からの権限合成を拒否する。</summary>
    public Task HandleAsync(AuthorizationHandlerContext context)
    {
        if (context.User.Identities.ToArray() is [var identity] && identity.IsAuthenticated && identity.AuthenticationType == Scheme &&
            context.Requirements.OfType<SingleAuthenticationSchemeRequirement>().All(r => r.Scheme == Scheme))
        {
            context.Succeed(this);
        }
        return Task.CompletedTask;
    }
}
