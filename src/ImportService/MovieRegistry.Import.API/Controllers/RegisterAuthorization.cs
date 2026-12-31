using System.Security.Claims;
using System.Globalization;
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using MovieCollector.Shared.Authorization;
using MovieRegistry.Import.API.Domain.Entities;

namespace MovieRegistry.Import.API.Controllers;

internal sealed class RegisterAuthorization(bool executionEnabled)
{
    internal static RegisterAuthorization Register(WebApplicationBuilder builder)
    {
        var executionEnabled = builder.Configuration.GetValue<bool>("MovieRegisterApi:UseInternalCatalog");
        if (executionEnabled)
        {
            var configuration = builder.Configuration;
            var registerId = GetRegisterCaller(configuration);
            if (configuration.GetSection("EntraM2M:PermissionClientAllowlist:" + ApplicationPermissions.ImportTaskVerify)
                    .Get<string[]>() is not { Length: > 0 } callers ||
                callers.Any(caller => Guid.TryParse(caller, out var id) && id == registerId))
                throw new InvalidOperationException("Register 専用の送信 caller と Collector 専用の照会 caller を設定してください。");

            builder.Services.AddEntraM2MAuthentication(configuration);
        }

        builder.Services.AddFirebaseHumanAuthentication(builder.Configuration);
        builder.Services.AddUserAuthorizationClient(builder.Configuration, builder.Environment);
        builder.Services.AddScoped<IAuthorizationHandler, RegisterCurrentAuthorizationHandler>();
        builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, RegisterAuthorizationResultHandler>();
        builder.Services.AddAuthorization(options =>
        {
            options.DefaultPolicy =
                new AuthorizationPolicyBuilder(FirebaseHumanDefaults.AuthenticationScheme)
                    .RequireAssertion(_ => false).Build();
        });
        return new(executionEnabled);
    }

    internal static Guid GetRegisterCaller(IConfiguration configuration)
    {
        if (!Guid.TryParse(configuration["M2MClients:Catalog:ClientId"], out var registerId) || registerId == Guid.Empty ||
            !Guid.TryParse(configuration["M2MClients:UserAuthorization:ClientId"], out var checkId) || checkId != registerId)
            throw new InvalidOperationException("Catalog と UserAuthorization に同じ Register 専用 caller を設定してください。");
        return registerId;
    }

    internal bool ExecutionEnabled => executionEnabled;

    internal void ConfigureControllers(IMvcBuilder controllers) =>
        controllers.ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new ImportAuthorizationFeature(executionEnabled)));

    private sealed class ImportAuthorizationFeature(bool enabled) : IApplicationFeatureProvider<ControllerFeature>
    {
        /// <summary>実行時認可を有効にした場合だけインポート受付と内部照会を公開する。</summary>
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            if (!enabled)
            {
                feature.Controllers.Remove(typeof(InternalImportAuthorizationController).GetTypeInfo());
                feature.Controllers.Remove(typeof(MoviesController).GetTypeInfo());
                feature.Controllers.Remove(typeof(BroadcastImportsController).GetTypeInfo());
            }
        }
    }

    internal void ConfigureEndpoint(EndpointBuilder endpoint)
    {
        var action = endpoint.Metadata.OfType<ControllerActionDescriptor>().FirstOrDefault();
        if (action is null) return;

        var internalCheck = action.ControllerTypeInfo.AsType() == typeof(InternalImportAuthorizationController);
        if (endpoint.Metadata.OfType<IAllowAnonymous>().Any() ||
            endpoint.Metadata.OfType<IAuthorizeData>().ToArray() is not [var policy] ||
            !string.IsNullOrEmpty(policy.Roles) || !string.IsNullOrEmpty(policy.AuthenticationSchemes) ||
            (internalCheck ? !executionEnabled || policy.Policy != EntraM2MDefaults.ImportTaskVerifyPolicy
                : policy.Policy is not (FirebaseHumanDefaults.WriterCurrentPolicy or FirebaseHumanDefaults.AdminCurrentPolicy)))
        {
            throw new InvalidOperationException($"Register の認可ポリシーが不正です: {action.DisplayName}");
        }

    }

    internal static ImportTaskRequester? GetRequester(ClaimsPrincipal principal)
    {
        if (principal.Identities.ToArray() is not [var identity] ||
            !identity.IsAuthenticated || identity.AuthenticationType != FirebaseHumanDefaults.AuthenticationScheme ||
            !Guid.TryParse(identity.FindFirst("app_user_id")?.Value, out var appUserId) || appUserId == Guid.Empty ||
            !long.TryParse(identity.FindFirst("claims_version")?.Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out var version) || version is < 1 or > AuthorizationCheckContract.MaximumVersion)
            return null;

        return new(ImportTaskActorKind.Human, AppUserId: appUserId, ClaimsVersion: version);
    }
}
