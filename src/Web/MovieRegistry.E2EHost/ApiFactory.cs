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
            .ReplaceService<IModelCustomizer, E2EModelCustomizer>()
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

/// <summary>SQL Server 専用の列定義を UI テスト内だけで SQLite に適合させる。</summary>
internal sealed class E2EModelCustomizer : ModelCustomizer
{
    /// <summary>EF Core のモデル構築依存を受け取る。</summary>
    public E2EModelCustomizer(ModelCustomizerDependencies dependencies) : base(dependencies)
    {
    }

    /// <inheritdoc />
    public override void Customize(ModelBuilder modelBuilder, DbContext context)
    {
        base.Customize(modelBuilder, context);
        if (context is not UserManager.API.Infrastructures.Repository.UserDbContext) return;

        modelBuilder.Entity<UserManager.API.Domain.Entities.DocumentVersion>()
            .Property(d => d.Kind).UseCollation("BINARY");

        var actions = modelBuilder.Entity<UserManager.API.Domain.Entities.DocumentAction>();
        actions.Property(a => a.Kind).UseCollation("BINARY");
        actions.Property(a => a.Action).UseCollation("BINARY");
        actions.Property(a => a.ActedAt).HasDefaultValueSql("CURRENT_TIMESTAMP");
        actions.ToTable("DocumentActions", table =>
            table.HasCheckConstraint("CK_DocumentActions_Source", "length(rtrim([Source])) > 0"));
        modelBuilder.Entity<UserManager.API.Domain.Entities.InitialDocumentExemption>()
            .Property(e => e.Kind).UseCollation("BINARY");

        var users = modelBuilder.Entity<UserManager.API.Domain.Entities.User>();
        users.Property(u => u.NormalizedEmail)
            .HasComputedColumnSql("upper(trim([Email]))", stored: true)
            .UseCollation("BINARY");
        // SQLite は rowversion を生成しない。実際の競合検証は SQL Server 結合テストで行う。
        users.Property(u => u.RowVersion).HasColumnType("BLOB").ValueGeneratedNever();

        var identities = modelBuilder.Entity<UserManager.API.Domain.Entities.UserIdentity>();
        identities.Property(i => i.IdentityProvider).UseCollation("BINARY");
        identities.Property(i => i.Issuer).UseCollation("BINARY");
        identities.Property(i => i.ExternalUserId).UseCollation("BINARY");
        identities.ToTable("UserIdentities", table =>
            table.HasCheckConstraint("CK_UserIdentities_IdentityProvider", "[IdentityProvider] = 'Firebase'"));

        var invitations = modelBuilder.Entity<UserManager.API.Domain.Entities.UserInvitation>();
        invitations.Property(i => i.RowVersion).HasColumnType("BLOB").ValueGeneratedNever();
        invitations.Property(i => i.CandidateIssuer).UseCollation("BINARY");
        invitations.Property(i => i.CandidateFirebaseUid).UseCollation("BINARY");
        invitations.Property(i => i.CandidateProviderSubject).UseCollation("BINARY");
        invitations.ToTable("UserInvitations", table =>
            table.HasCheckConstraint("CK_UserInvitations_InitialRole", "[InitialRole] IN ('User', 'Writer', 'Admin')"));

        var sync = modelBuilder.Entity<UserManager.API.Domain.Entities.ClaimsSyncState>();
        sync.Property(s => s.RowVersion).HasColumnType("BLOB").ValueGeneratedNever();
        sync.ToTable("ClaimsSyncStates", table =>
            table.HasCheckConstraint("CK_ClaimsSyncStates_Status", "[Status] IN ('Pending', 'Synced', 'Error', 'Unknown')"));

        var audit = modelBuilder.Entity<UserManager.API.Domain.Entities.UserAuditLog>();
        audit.Property(a => a.OperationId).UseCollation("BINARY");
        audit.Property(a => a.ActorFirebaseIssuer).UseCollation("BINARY");
        audit.Property(a => a.ActorFirebaseUid).UseCollation("BINARY");
        audit.HasIndex(a => new { a.ActorUserId, a.Action, a.OperationId })
            .HasFilter("[IsOperationReceipt] = 1 AND [ActorIdKind] = 'InternalUserId'");
        audit.HasIndex(a => new { a.ActorFirebaseIssuer, a.ActorFirebaseUid, a.Action, a.OperationId })
            .HasFilter("[IsOperationReceipt] = 1 AND [ActorIdKind] = 'FirebaseUid'");
        audit.ToTable("UserAuditLogs", table => table.HasCheckConstraint("CK_UserAuditLogs_OperationReceipt",
            """
            [IsOperationReceipt] = 0 OR (
                [OperationId] IS NOT NULL AND length([OperationId]) > 0 AND [RequestHash] IS NOT NULL AND (
                    ([Result] = 'Success' AND [ActorIdKind] = 'InternalUserId' AND [TargetIdKind] = 'InternalUserId')
                    OR ([ActorIdKind] = 'FirebaseUid' AND [ActorFirebaseIssuer] IS NOT NULL
                        AND [ActorFirebaseUid] IS NOT NULL AND [TargetIdKind] = 'InvitationId'
                        AND [Result] IN ('Success', 'Failure'))
                )
            )
            """));
    }
}
