using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace MovieRegistry.E2EHost;

internal sealed class ApiFactory<TProgram>(string contentRoot, Action<IServiceCollection> configure, bool emulator = false,
    IReadOnlyDictionary<string, string?>? settings = null)
    : WebApplicationFactory<TProgram> where TProgram : class
{
    private Dictionary<string, string?> AuthenticationSettings => new()
    {
        ["Firebase:ProjectId"] = EmulatorAuthentication.ProjectId,
        ["M2MClients:UserAuthorization:Enabled"] = "true",
        ["M2MClients:UserAuthorization:Instance"] = "https://127.0.0.1:6443/",
        ["M2MClients:UserAuthorization:BaseUrl"] = "http://127.0.0.1:6443/internal/v1/authorization/",
        ["M2MClients:UserAuthorization:TenantId"] = "11111111-1111-1111-1111-111111111111",
        ["M2MClients:UserAuthorization:ClientId"] = "22222222-2222-2222-2222-222222222222",
        ["M2MClients:UserAuthorization:ClientSecret"] = "fixture-only",
        ["M2MClients:UserAuthorization:Scope"] = "api://authorization/.default",
    };

    /// <inheritdoc />
    protected override IHost CreateHost(IHostBuilder builder)
    {
        // 最小ホストがサービス登録中に認証設定を参照するため、起動前に設定する。
        builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(AuthenticationSettings).AddInMemoryCollection(settings));
        return base.CreateHost(builder);
    }

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseContentRoot(contentRoot).UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=unused;Database=e2e;Trusted_Connection=True",
                ["ConnectionStrings:ImportTasks"] = "Server=unused;Database=e2e;Trusted_Connection=True",
                ["ConnectionStrings:Redis"] = "",
                ["BlobStorage:ConnectionString"] = "UseDevelopmentStorage=true",
                ["Migrations:RunOnStartup"] = "false",
                ["Tmdb:ApiKey"] = "e2e-unused",
            }).AddInMemoryCollection(AuthenticationSettings).AddInMemoryCollection(settings));
        builder.ConfigureServices(services =>
        {
            if (emulator)
            {
                EmulatorAuthentication.UseEmulatorTokens(services);
            }
            else
            {
                services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, E2EAuthentication>(E2EAuthentication.SchemeName, _ => { });
                services.PostConfigure<JwtBearerOptions>(FirebaseHumanDefaults.AuthenticationScheme,
                    options => options.ForwardDefault = E2EAuthentication.SchemeName);
                services.PostConfigure<JwtBearerOptions>(EntraM2MDefaults.AuthenticationScheme,
                    options => options.ForwardDefault = E2EAuthentication.SchemeName);
            }
            configure(services);
        });
    }
}

internal static class TestDatabase
{
    internal static void Replace<TContext>(IServiceCollection services) where TContext : DbContext
    {
        services.RemoveAll<TContext>();
        services.RemoveAll<DbContextOptions<TContext>>();
        services.RemoveAll<IDbContextOptionsConfiguration<TContext>>();
        services.RemoveAll<IDbContextFactory<TContext>>();
        services.AddSingleton(_ => new DatabaseFile());
        services.AddDbContextFactory<TContext>((provider, options) => options
            .UseSqlite($"Data Source={provider.GetRequiredService<DatabaseFile>().Path};Pooling=False;Default Timeout=30")
            .AddInterceptors(new GuidFunctionInterceptor()));
        services.Insert(0, ServiceDescriptor.Singleton<IHostedService, DatabaseInitializer<TContext>>());
    }

    internal static async Task CreateAsync<TContext>(IServiceProvider services) where TContext : DbContext
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TContext>().Database.EnsureCreatedAsync();
    }
}

internal sealed class DatabaseFile : IDisposable
{
    internal string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"movie-registry-e2e-{Guid.NewGuid():N}.db");

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" }) File.Delete(Path + suffix);
    }
}

internal sealed class GuidFunctionInterceptor : DbConnectionInterceptor
{
    /// <inheritdoc />
    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
        => ((SqliteConnection)connection).CreateFunction("NEWSEQUENTIALID", () => Guid.NewGuid().ToString().ToUpperInvariant());

    /// <inheritdoc />
    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        ConnectionOpened(connection, eventData);
        return Task.CompletedTask;
    }
}

internal sealed class DatabaseInitializer<TContext>(IServiceProvider services) : IHostedService where TContext : DbContext
{
    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => TestDatabase.CreateAsync<TContext>(services);

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
