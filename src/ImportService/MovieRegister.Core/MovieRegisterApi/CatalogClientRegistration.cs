using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MovieRegister.Services;

namespace MovieRegister.MovieRegisterApi;

/// <summary>Register API と CLI に共通の送信専用クライアント登録。</summary>
public static class CatalogClientRegistration
{
    /// <summary>内部カタログ用の CCF クライアントを登録する。</summary>
    public static IServiceCollection AddMovieRegisterCatalogClient(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment,
        Action<IServiceProvider, HttpClient>? configureInternalClient = null,
        Action<IServiceProvider, HttpRequestMessage>? configureMovieWrite = null)
    {
        services.AddEntraM2MHttpClient("Catalog", configuration, environment);
        services.AddTransient<IMovieRegisterApiClient>(sp =>
        {
            var client = sp.GetRequiredService<IHttpClientFactory>().CreateClient("Catalog");
            configureInternalClient?.Invoke(sp, client);
            return new MovieRegisterApiClient(client, configureMovieWrite is null ? null : request => configureMovieWrite(sp, request));
        });
        return services;
    }
}
