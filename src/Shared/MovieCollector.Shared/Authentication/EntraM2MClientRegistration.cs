using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MovieCollector.Shared.Authorization;
using MovieRegister.Options;
using MovieRegister.Services;

namespace MovieRegister.MovieRegisterApi;

/// <summary>送信先ごとの Entra CCF クライアントを登録する。</summary>
public static class EntraM2MClientRegistration
{
    /// <summary>対象名ごとに資格情報・scope・MSAL キャッシュ・HTTP transport を独立させる。</summary>
    public static IHttpClientBuilder AddEntraM2MHttpClient(this IServiceCollection services, string target,
        IConfiguration configuration, IHostEnvironment environment)
    {
        var section = $"M2MClients:{target}";
        var options = configuration.GetSection(section).Get<M2MClientOptions>() ?? new();
        if (!options.Enabled)
            throw new InvalidOperationException($"{section}:Enabled を無効にできません。");
        EntraIdTokenProvider.ValidateOptions(options, section);
        var baseUri = ValidateBaseUrl(options.BaseUrl, environment, options.AllowLocalDockerHttp);
        var route = target switch
        {
            "Catalog" => "/internal/v1/catalog",
            "UserAuthorization" => AuthorizationCheckContract.Route,
            "ImportTaskAuthorization" => ImportTaskContext.Route,
            _ => null
        };
        if (route is not null && baseUri.AbsolutePath.TrimEnd('/') != route)
            throw new InvalidOperationException($"{section}:BaseUrl は {route}/ を指定してください。");

        services.AddKeyedSingleton<IEntraIdTokenProvider>(target, (_, _) =>
            new EntraIdTokenProvider(Microsoft.Extensions.Options.Options.Create<AzureAdOptions>(options)));
        return services.AddHttpClient(target, client => client.BaseAddress = baseUri)
            .ConfigurePrimaryHttpMessageHandler(CreateTransport)
            .AddHttpMessageHandler(sp => new EntraIdAuthorizationHandler(
                sp.GetRequiredKeyedService<IEntraIdTokenProvider>(target),
                Microsoft.Extensions.Options.Options.Create<AzureAdOptions>(options), baseUri));
    }

    internal static HttpMessageHandler CreateTransport() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false
    };

    internal static bool IsLocal(IHostEnvironment environment) =>
        environment.IsDevelopment() || environment.IsEnvironment("Testing");

    internal static Uri ValidateBaseUrl(string value, IHostEnvironment environment, bool allowLocalDockerHttp)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && !(IsLocal(environment) && uri.Scheme == Uri.UriSchemeHttp &&
                (uri.IsLoopback || (allowLocalDockerHttp && IsLocalDockerEndpoint(uri))))) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            throw new InvalidOperationException("M2M 接続先には有効な HTTPS URL が必要です。開発・検証時は loopback と指定のローカル Docker 接続先の HTTP も利用できます。");
        return new Uri(uri.AbsoluteUri.TrimEnd('/') + "/");
    }

    private static bool IsLocalDockerEndpoint(Uri uri) =>
        ((uri.Host.Equals("collector", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath.TrimEnd('/') == "/internal/v1/catalog") ||
          (uri.Host.Equals("usermanager", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath.TrimEnd('/') == AuthorizationCheckContract.Route) ||
          (uri.Host.Equals("register", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath.TrimEnd('/') == ImportTaskContext.Route)) ||
        (uri.Host.Equals("host.docker.internal", StringComparison.OrdinalIgnoreCase) &&
        (uri.AbsolutePath.TrimEnd('/') == "/internal/v1/catalog" ||
         uri.AbsolutePath.TrimEnd('/') == AuthorizationCheckContract.Route ||
         uri.AbsolutePath.TrimEnd('/') == ImportTaskContext.Route));
}
