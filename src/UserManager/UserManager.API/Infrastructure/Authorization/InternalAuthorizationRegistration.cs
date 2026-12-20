using System.Reflection;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;
using UserManager.API.Application.Services;
using UserManager.API.Controllers;

namespace UserManager.API.Infrastructure.Authorization;

internal static class InternalAuthorizationRegistration
{
    internal static IMvcBuilder AddInternalAuthorization(this IMvcBuilder mvc, IConfiguration configuration)
    {
        var enabled = configuration.GetValue<bool>("InternalAuthorization:Enabled");
        if (enabled)
        {
            if (!configuration.GetValue<bool>("FirebaseAdmin:Enabled"))
                throw new InvalidOperationException("最新権限照会には Firebase 管理の有効化が必要です。");

            mvc.Services.AddEntraM2MAuthentication(configuration);
            mvc.Services.AddScoped<InternalAuthorizationService>();
        }
        mvc.ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new AuthorizationControllerProvider(enabled, configuration.GetValue<bool>("Friends:Enabled"))));
        return mvc;
    }

    private sealed class AuthorizationControllerProvider(bool enabled, bool friendsEnabled) : IApplicationFeatureProvider<ControllerFeature>
    {
        /// <summary>明示的に有効化されていない環境では照会ルートを公開しない。</summary>
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            if (!friendsEnabled)
                feature.Controllers.Remove(typeof(FriendsController).GetTypeInfo());
            if (!enabled)
                feature.Controllers.Remove(typeof(InternalAuthorizationController).GetTypeInfo());
        }
    }
}
