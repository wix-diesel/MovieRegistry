using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Mvc.Controllers;
using MovieRegistry.Catalog.API.Controllers.InternalCatalog;
using MovieCollector.Shared.Authorization;

namespace MovieRegistry.Catalog.API.Controllers;

internal static class CollectorAuthorization
{
    internal static void Register(WebApplicationBuilder builder)
    {
        builder.Services.AddFirebaseHumanAuthentication(builder.Configuration);
        builder.Services.AddUserAuthorizationClient(builder.Configuration, builder.Environment);
        builder.Services.AddScoped<IAuthorizationHandler, CollectorCurrentAuthorizationHandler>();
        builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, CollectorAuthorizationResultHandler>();
        var enforceDocuments = builder.Configuration.GetValue<bool>("Documents:EnforcementEnabled");
        builder.Services.AddAuthorization(options =>
        {
            options.DefaultPolicy =
                new AuthorizationPolicyBuilder(FirebaseHumanDefaults.AuthenticationScheme)
                    .RequireAssertion(_ => false).Build();

            if (!enforceDocuments)
                return;

            foreach (var name in new[] { FirebaseHumanDefaults.ReaderPolicy, FirebaseHumanDefaults.PersonalWritePolicy })
            {
                options.AddPolicy(name, new AuthorizationPolicyBuilder(options.GetPolicy(name)!)
                    .AddRequirements(new FirebaseHumanDocumentRequirement()).Build());
            }
        });
        builder.Services.AddScoped<Application.Services.MovieSharingService>();
        builder.Services.AddScoped<UserContextHelper>();
    }

    internal static void ConfigureEndpoint(EndpointBuilder endpoint)
    {
        var action = endpoint.Metadata.OfType<ControllerActionDescriptor>().FirstOrDefault();
        if (action is null) return;

        var policies = endpoint.Metadata.OfType<IAuthorizeData>().ToArray();
        if (endpoint.Metadata.OfType<IAllowAnonymous>().Any() ||
            policies is not [var policy] || !string.IsNullOrEmpty(policy.Roles) ||
            !string.IsNullOrEmpty(policy.AuthenticationSchemes))
        {
            throw InvalidPolicy(action);
        }

        if (typeof(InternalCatalogControllerBase).IsAssignableFrom(action.ControllerTypeInfo))
        {
            if (policy.Policy != EntraM2MDefaults.CatalogImportPolicy) throw InvalidPolicy(action);
            return;
        }

        if (policy.Policy is not (FirebaseHumanDefaults.ReaderPolicy or FirebaseHumanDefaults.PersonalWritePolicy or
            FirebaseHumanDefaults.CurrentPolicy or FirebaseHumanDefaults.WriterCurrentPolicy))
            throw InvalidPolicy(action);
    }

    private static InvalidOperationException InvalidPolicy(ControllerActionDescriptor action) =>
        new($"Collector の認可ポリシーが不正です: {action.DisplayName}");
}
