using Microsoft.AspNetCore.Authorization;

namespace Microsoft.Extensions.Hosting;

/// <summary>UserManager による最新権限の検証を要求する。</summary>
public sealed record FirebaseHumanCurrentRequirement(string MinimumRole) : IAuthorizationRequirement
{
    /// <summary>要求するロール階層にトークンのロールが含まれるかを判定する。</summary>
    public bool AllowsRole(string? role) => MinimumRole switch
    {
        AppRoles.User => role is AppRoles.User or AppRoles.Writer or AppRoles.Admin,
        AppRoles.Writer => role is AppRoles.Writer or AppRoles.Admin,
        AppRoles.Admin => role is AppRoles.Admin,
        _ => false
    };
}
