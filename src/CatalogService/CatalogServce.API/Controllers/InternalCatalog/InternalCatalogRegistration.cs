using MovieRegister.MovieRegisterApi;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Mvc.Controllers;

namespace MovieRegistry.Catalog.API.Controllers.InternalCatalog;

/// <summary>内部カタログ API を明示設定で登録する。</summary>
public static class InternalCatalogRegistration
{
    /// <summary>明示設定がある場合だけ内部コントローラと専用認証を有効にする。</summary>
    public static IMvcBuilder AddInternalCatalog(this IMvcBuilder mvc, IConfiguration configuration, IHostEnvironment environment)
    {
        var enabled = configuration.GetValue<bool>("InternalCatalog:Enabled");
        if (enabled)
        {
            mvc.Services.AddEntraM2MAuthentication(configuration);
            var human = ReadCallers(configuration, "HumanTaskCallerClientIds");
            var service = ReadCallers(configuration, "ServiceTaskCallerClientIds");
            var allowed = ReadCallers(configuration, "PermissionClientAllowlist:" + ApplicationPermissions.CatalogImport);
            if (human.Overlaps(service) || !allowed.SetEquals(human.Concat(service)))
                throw new InvalidOperationException("カタログ caller を人間タスク用とサービス用のどちらか一方に明示してください。");

            mvc.Services.AddSingleton(new CatalogTaskCallers(human, service));
            if (human.Count > 0)
            {
#pragma warning disable EXTEXP0001
                mvc.Services.AddEntraM2MHttpClient("ImportTaskAuthorization", configuration, environment)
                    .RemoveAllResilienceHandlers()
#pragma warning restore EXTEXP0001
                    .RemoveAllLoggers()
                    .ConfigureHttpClient(client =>
                    {
                        client.Timeout = TimeSpan.FromSeconds(10);
                        client.MaxResponseContentBufferSize = 1024;
                    });
            }
            mvc.Services.AddScoped<MovieRegistry.Catalog.API.Application.Services.CatalogMovieService>();
        }
        mvc.ConfigureApplicationPartManager(manager => manager.FeatureProviders.Add(new CatalogFeatureProvider(enabled)));
        return mvc;
    }

    private static HashSet<Guid> ReadCallers(IConfiguration configuration, string key)
    {
        var callers = configuration.GetSection("EntraM2M:" + key).Get<string[]>() ?? [];
        var ids = new HashSet<Guid>();
        foreach (var caller in callers)
        {
            if (!Guid.TryParseExact(caller, "D", out var id) || id == Guid.Empty || !ids.Add(id))
                throw new InvalidOperationException("内部カタログの caller に一意なクライアント ID を指定してください。");
        }
        return ids;
    }

    private sealed class CatalogFeatureProvider(bool enabled) : IApplicationFeatureProvider<ControllerFeature>
    {
        /// <summary>無効時はルート自体を公開しない。</summary>
        public void PopulateFeature(IEnumerable<ApplicationPart> parts, ControllerFeature feature)
        {
            if (enabled) return;
            foreach (var type in feature.Controllers.Where(type => typeof(InternalCatalogControllerBase).IsAssignableFrom(type)).ToArray())
                feature.Controllers.Remove(type);
        }
    }
}
