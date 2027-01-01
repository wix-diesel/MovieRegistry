using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MovieCollector.Tests.Integration;

namespace MovieCollector.Tests.Authorization;

/// <summary>本番のルートと認可を維持し、外部接続だけを止める棚卸し用ホスト。</summary>
internal sealed class AuthorizationApiFactory<TProgram>(string environment)
    : WebApplicationFactory<TProgram> where TProgram : class
{
    /// <inheritdoc />
    protected override IHost CreateHost(IHostBuilder builder)
    {
        // RegisterはBuildより前に接続文字列を読むため、entry pointの引数にも設定を渡す。
        builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(Settings));
        return base.CreateHost(builder);
    }

    private static readonly Dictionary<string, string?> Settings = new()
    {
        ["Firebase:ProjectId"] = "authorization-fixture",
        ["M2MClients:UserAuthorization:Instance"] = "https://login.microsoftonline.com/",
        ["M2MClients:UserAuthorization:BaseUrl"] = "https://authorization.example.test/internal/v1/authorization/",
        ["M2MClients:UserAuthorization:TenantId"] = "11111111-1111-1111-1111-111111111111",
        ["M2MClients:UserAuthorization:ClientId"] = "22222222-2222-2222-2222-222222222222",
        ["M2MClients:UserAuthorization:ClientSecret"] = "fixture-only",
        ["M2MClients:UserAuthorization:Scope"] = "api://authorization/.default",
        ["ConnectionStrings:DefaultConnection"] = "Server=unused;Database=authorization;Trusted_Connection=True",
        ["ImportJob:ExecutionMode"] = "Local",
        ["Cosmos:Endpoint"] = "https://cosmos.example.test/",
        ["ConnectionStrings:ImportTasks"] = "Server=unused;Database=authorization;Trusted_Connection=True",
        ["ConnectionStrings:Redis"] = "",
        ["BlobStorage:ConnectionString"] = "UseDevelopmentStorage=true",
        ["Migrations:RunOnStartup"] = "false",
    };

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(Settings));
        builder.ConfigureServices(services =>
        {
            // DB・外部APIへ接続するワーカーは、このテストでは起動しない。
            foreach (var descriptor in services.Where(descriptor =>
                descriptor.ServiceType == typeof(IHostedService) &&
                descriptor.ImplementationType?.Assembly == typeof(TProgram).Assembly).ToArray())
            {
                services.Remove(descriptor);
            }
        });
    }
}
