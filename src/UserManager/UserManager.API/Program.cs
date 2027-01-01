using System.Threading.RateLimiting;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Metrics;
using Microsoft.Extensions.DependencyInjection.Extensions;
using UserManager.Cosmos;
using UserManager.API.Application.Interfaces;
using UserManager.API.Application.Mappers;
using UserManager.API.Application.Services;
using UserManager.API.Cli;
using UserManager.API.Infrastructure.Authorization;
using UserManager.API.Infrastructure.Firebase;
using UserManager.API.Infrastructure.Storage;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API;

public class Program
{
    /// <summary>HTTP API または運用コマンドを実行する。</summary>
    public static async Task<int> Main(string[] args)
    {
        if (args is [InitializeCosmosEmulatorCommand.Name, ..])
            return await InitializeCosmosEmulatorCommand.RunAsync(args[1..]);
        if (args is [ClaimsSyncJob.Command, ..])
            return await ClaimsSyncJob.RunAsync(args[1..]);
        if (args is [RegisterDocumentCommand.Name, ..])
            return await RegisterDocumentCommand.RunAsync(args[1..]);
        if (args is [CancelDocumentCommand.Name, ..])
            return await CancelDocumentCommand.RunAsync(args[1..]);
        if (args is [InitializeDocumentExemptionsCommand.Name, ..])
            return await InitializeDocumentExemptionsCommand.RunAsync(args[1..]);

        var builder = WebApplication.CreateBuilder(args);
        builder.AddServiceDefaults();
        builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics.AddMeter(DocumentMonitoring.MeterName, CosmosStateStore.MeterName));

        builder.Services.AddFirebaseUserAdmin(builder.Configuration, builder.Environment);
        var firebaseAdminEnabled = builder.Configuration.GetValue<bool>("FirebaseAdmin:Enabled");
        var invitationRegistrationEnabled = builder.Configuration.GetValue<bool>("InvitationRegistration:Enabled");
        if (invitationRegistrationEnabled && !firebaseAdminEnabled)
            throw new InvalidOperationException("招待申請には Firebase 管理の有効化が必要です。");
        var invitationApprovalEnabled = invitationRegistrationEnabled &&
            builder.Configuration.GetValue<bool>("InvitationApproval:Enabled");
        builder.Services.AddControllers().UseAdminUsersMode(firebaseAdminEnabled, invitationRegistrationEnabled,
                invitationApprovalEnabled, builder.Configuration.GetValue<bool>("UserInvitations:Enabled"))
            .AddInternalAuthorization(builder.Configuration);

        builder.Services.AddOpenApi();
        builder.Services.AddOpenApiDocumentWithBearer("UserManager API");

        // CORS設定をappsettingsから読み込み登録
        builder.Services.AddConfiguredCors(builder.Configuration);

        RegisterServices(builder, firebaseAdminEnabled);
        AddFriendServices(builder.Services);
        if (invitationRegistrationEnabled)
            AddInvitationRegistration(builder.Services);

        if (invitationApprovalEnabled)
            builder.Services.AddScoped<InvitationApprovalService>();

        var app = builder.Build();

        app.MapDefaultEndpoints();
        // ACA のプローブはプロセスの応答だけを確認する。
        if (!app.Environment.IsDevelopment())
        {
            app.MapHealthChecks("/alive", new HealthCheckOptions
            {
                Predicate = check => check.Tags.Contains("live")
            }).AllowAnonymous();
        }

        if (app.Environment.IsDevelopment())
        {
            app.UseSwaggerUiWithRootRedirect();
        }

        app.UseHttpsRedirection();
        app.UseCors();
        app.Use(async (context, next) =>
        {
            // MVC に到達しない認証・認可エラーにも保存禁止の指定を反映する。
            if (context.GetEndpoint()?.Metadata.GetMetadata<ResponseCacheAttribute>()?.NoStore == true)
                context.Response.Headers.CacheControl = "no-store";
            await next(context);
        });
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.MapControllers();

        await app.RunAsync();
        return 0;
    }

    internal static bool ShouldRunMigrations(IConfiguration configuration, IHostEnvironment environment)
    {
        var enabled = configuration.GetValue("Migrations:RunOnStartup", false);
        if (enabled && !environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
            throw new InvalidOperationException("本番環境では起動時のDB Migrationを実行できません。明示的な保守工程で適用してください。");
        return enabled;
    }

    internal static string? ConfigureSqlConnectionPool(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return connectionString;
        var builder = new SqlConnectionStringBuilder(connectionString);
        if (!builder.ShouldSerialize("Max Pool Size"))
            builder.MaxPoolSize = Math.Max(10, builder.MinPoolSize);
        return builder.ConnectionString;
    }

    internal static void AddFriendServices(IServiceCollection services)
    {
        services.AddScoped<FriendService>();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("FriendRegistration", context =>
                RateLimitPartition.GetFixedWindowLimiter(context.User.FindFirst("app_user_id")?.Value ?? "",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
                    }));
        });
    }

    private static void AddInvitationRegistration(IServiceCollection services)
    {
        services.AddScoped<InvitationActivationService>();
        services.AddScoped<InvitationRegistrationService>();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("InvitationRegistration", PartitionByApplicantAndEndpoint);
            options.AddPolicy("InvitationPreview", PartitionByApplicantAndEndpoint);

            options.OnRejected = async (rejected, ct) =>
            {
                var context = rejected.HttpContext;
                context.Response.Headers.CacheControl = "no-store";
                if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    context.Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString(
                        System.Globalization.CultureInfo.InvariantCulture);
                await Results.Problem(statusCode: StatusCodes.Status429TooManyRequests,
                    extensions: new Dictionary<string, object?>
                    {
                        ["code"] = context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName == "FriendRegistration"
                            ? "friend_rate_limited" : "invitation_rate_limited",
                        ["traceId"] = context.TraceIdentifier
                    }).ExecuteAsync(context);
            };
        });

        static RateLimitPartition<(string? Issuer, string? Uid, string? Endpoint)> PartitionByApplicantAndEndpoint(HttpContext context)
        {
            var issuer = context.User.FindFirst("iss")?.Value;
            var uid = context.User.FindFirst("sub")?.Value;
            var endpoint = context.GetEndpoint()?.DisplayName;
            return RateLimitPartition.GetFixedWindowLimiter((issuer, uid, endpoint), _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
            });
        }
    }

    private static void RegisterServices(WebApplicationBuilder builder, bool firebaseAdminEnabled)
    {
        builder.Services.AddFirebaseCurrentAuthorization(builder.Configuration);
        if (firebaseAdminEnabled)
        {
            builder.Services.AddScoped<FirebaseAdminUserService>();
            builder.Services.AddScoped<FirebaseAdminInvitationService>();
            builder.Services.AddOptions<AdminInvitationOptions>()
                .BindConfiguration("AdminInvitations")
                .Validate(options => options.DefaultExpiresInHours > 0 && options.HasValidOrigin(),
                    "招待の既定期限または公開オリジンが不正です。")
                .ValidateOnStart();
        }

        AddCosmosDatabase(builder.Services, builder.Configuration, builder.Environment);
        AddDocumentMarkdownStorage(builder.Services, builder.Configuration);

        builder.Services.AddScoped<IUserRepository, UserRepository>();
        builder.Services.AddScoped<UserManagementUnitOfWork>();
        builder.Services.AddScoped<IUserManagementUnitOfWork>(sp => sp.GetRequiredService<UserManagementUnitOfWork>());
        builder.Services.AddScoped<IUserService, UserService>();
        builder.Services.AddScoped<DocumentActionService>();
        builder.Services.AddScoped<DocumentStatusService>();
        builder.Services.AddScoped<DocumentVersionService>();
        builder.Services.AddScoped<UserMapper>();

        builder.Services.AddScoped<IUserAuditLogRepository, UserAuditLogRepository>();
        builder.Services.AddScoped<AdminUserMapper>();

        var containerName = builder.Configuration["BlobStorage:ContainerName"] ?? "thumbnails";
        builder.Services.AddSingleton(CreateBlobServiceClient(builder.Configuration));
        builder.Services.AddScoped<IThumbnailStorageService>(sp =>
            new AzureThumbnailStorageService(sp.GetRequiredService<BlobServiceClient>(), containerName));
    }

    internal static void AddDocumentMarkdownStorage(IServiceCollection services, IConfiguration configuration)
    {
        var containerName = configuration["Documents:MarkdownContainer"];
        services.AddSingleton(sp => new DocumentMarkdownStorage(string.IsNullOrWhiteSpace(containerName)
            ? null : sp.GetRequiredService<BlobServiceClient>().GetBlobContainerClient(containerName)));
    }

    internal static BlobServiceClient CreateBlobServiceClient(IConfiguration configuration) =>
        // Azurite と互換性のあるサービスバージョンを指定する。
        new(configuration["BlobStorage:ConnectionString"],
            new BlobClientOptions(BlobClientOptions.ServiceVersion.V2024_11_04));

    internal static void AddCosmosDatabase(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(_ =>
        {
            var endpoint = new Uri(configuration["Cosmos:Endpoint"] ??
                throw new InvalidOperationException("Cosmos:Endpoint を設定してください。"));
            if (environment.IsDevelopment() && configuration["Cosmos:EmulatorCertificatePath"] is { Length: > 0 } certificate)
                return UserManagerCosmosClient.CreateEmulator(endpoint, certificate);
            return UserManagerCosmosClient.Create(endpoint, configuration["Cosmos:ManagedIdentityClientId"]);
        });
        services.TryAddSingleton(sp => new CosmosStateStore(sp.GetRequiredService<Microsoft.Azure.Cosmos.CosmosClient>())
        {
            UseServerDeadlines = !(environment.IsDevelopment() &&
                configuration["Cosmos:EmulatorCertificatePath"] is { Length: > 0 })
        });
        services.TryAddScoped<UserDataSession, CosmosUserDataSession>();
        services.TryAddScoped<IUserIdentityRepository, CosmosIdentityRepository>();
        services.TryAddScoped<IUserInvitationRepository, CosmosInvitationRepository>();
        services.TryAddScoped<IClaimsSyncPersistence, CosmosClaimsSyncPersistence>();
        services.TryAddScoped<IClaimsSyncStateRepository, ClaimsSyncStateRepository>();
    }

    // 旧版の SQL 回帰試験専用。実行ホストの設定からは選択できない。
    internal static void AddLegacySqlTestDatabase(IServiceCollection services, string? connection)
    {
        services.AddDbContext<UserDbContext>(options => options.UseSqlServer(ConfigureSqlConnectionPool(connection)));
        AddLegacySqlTestServices(services);
    }

    internal static void AddLegacySqlTestServices(IServiceCollection services)
    {
        services.AddScoped<UserDataSession>(sp => new SqlUserDataSession(sp.GetRequiredService<UserDbContext>()));
        services.AddScoped<ICurrentUserStateReader, CurrentUserSqlStateReader>();
        services.AddScoped<IUserIdentityRepository, UserIdentityRepository>();
        services.AddScoped<IUserInvitationRepository, UserInvitationRepository>();
        services.AddScoped<IClaimsSyncPersistence, ClaimsSyncExecutionRepository>();
    }
}
