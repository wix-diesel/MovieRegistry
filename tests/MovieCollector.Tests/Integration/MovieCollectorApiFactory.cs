using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using System.Net.Http.Json;
using MovieCollector.Shared.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using CatalogProgram = MovieRegistry.Catalog.API.Program;

namespace MovieCollector.Tests.Integration;

/// <summary>
/// 本番の API パイプラインに、テスト専用の認証と DB を組み込むホスト。
/// </summary>
public class MovieCollectorApiFactory : WebApplicationFactory<CatalogProgram>
{
    /// <summary>ホストが起動時に検証するテスト用 Firebase プロジェクトを指定する。</summary>
    protected virtual string FirebaseProjectId => "collector-fixture";

    /// <summary>同期の検証時だけカタログのバックグラウンドサービスを起動する。</summary>
    protected virtual bool StartCatalogBackgroundServices => false;

    /// <inheritdoc />
    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Firebase:ProjectId"] = FirebaseProjectId,
            ["M2MClients:UserAuthorization:BaseUrl"] = "https://authorization.test/internal/v1/authorization/",
            ["M2MClients:UserAuthorization:TenantId"] = "11111111-1111-1111-1111-111111111111",
            ["M2MClients:UserAuthorization:ClientId"] = "22222222-2222-2222-2222-222222222222",
            ["M2MClients:UserAuthorization:ClientSecret"] = "fixture-only",
            ["M2MClients:UserAuthorization:Scope"] = "api://authorization/.default"
        }));
        return base.CreateHost(builder);
    }

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Migrations:RunOnStartup"] = "false",
                ["ConnectionStrings:Redis"] = "",
                ["BlobStorage:ConnectionString"] = "",
            }));

        builder.ConfigureServices(services =>
        {
            services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(
                TestAuthenticationHandler.SchemeName, _ => { });
            services.PostConfigure<JwtBearerOptions>(FirebaseHumanDefaults.AuthenticationScheme, options =>
                options.ForwardDefaultSelector = context =>
                    context.Request.Headers.Authorization.ToString() is "Bearer User" or "Bearer OtherUser" or
                        "Bearer MigratedUser" or "Bearer MigratedOtherUser" or "Bearer Writer" or "Bearer Admin" or "Bearer NoRole" or "Bearer Invalid"
                        ? TestAuthenticationHandler.SchemeName : null);
            services.AddHttpClient("UserAuthorization")
                .ConfigurePrimaryHttpMessageHandler(() => new TestAuthorizationTransport());
            services.AddKeyedSingleton<MovieRegister.Services.IEntraIdTokenProvider, TestTokenProvider>("UserAuthorization");

            // 外部サービスへ接続する定期取り込みは HTTP 結合テストでは起動しない。
            if (!StartCatalogBackgroundServices)
            {
                foreach (var descriptor in services.Where(descriptor =>
                    descriptor.ServiceType == typeof(IHostedService) &&
                    descriptor.ImplementationType?.Assembly == typeof(CatalogProgram).Assembly).ToArray())
                {
                    services.Remove(descriptor);
                }
            }

            services.RemoveAll<MovieDbContext>();
            services.RemoveAll<DbContextOptions<MovieDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<MovieDbContext>>();
            services.AddSingleton(_ =>
            {
                var connection = new SqliteConnection("Data Source=:memory:");
                connection.Open();
                return connection;
            });
            services.AddDbContext<MovieDbContext>((provider, options) =>
                options.UseSqlite(provider.GetRequiredService<SqliteConnection>()));
        });
    }

    /// <summary>
    /// 指定したテストユーザーで API にアクセスするクライアントを生成する。
    /// </summary>
    public HttpClient CreateTestClient(string? user = null)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
        });
        if (user is not null)
        {
            client.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", user);
        }
        return client;
    }

    private sealed class TestTokenProvider : MovieRegister.Services.IEntraIdTokenProvider
    {
        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult("fixture-ccf");
    }

    private sealed class TestAuthorizationTransport : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new AuthorizationCheckDecision(true, AuthorizationCheckContract.Allowed, 1, Guid.NewGuid()))
            });
    }
}
