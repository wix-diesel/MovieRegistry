using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MovieCollector.Shared.Authorization;
using MovieRegistry.Import.API.Application.Background;
using MovieRegistry.Import.API.Application.Mappers;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Controllers;
using MovieRegistry.Import.API.Infrastructures;
using MovieRegistry.Import.API.Infrastructures.Repository;
using MovieRegister.MovieRegisterApi;
using MovieRegister.Options;
using MovieRegister.Services;
using MovieRegister.Tmdb;

namespace MovieRegistry.Import.API;

public partial class Program
{
    public static async Task Main(string[] args)
    {
        if (args is ["--migrate-import-payloads"])
        {
            var migration = Host.CreateApplicationBuilder();
            AddImportPersistence(migration.Services, migration.Configuration);
            migration.Services.AddSingleton<LegacyImportPayloadMigration>();
            using var host = migration.Build();
            using var canceled = new CancellationTokenSource();
            Console.CancelKeyPress += CancelMigration;
            try
            {
                Environment.ExitCode = await host.Services.GetRequiredService<LegacyImportPayloadMigration>()
                    .RunAsync(canceled.Token) ? 0 : 1;
            }
            finally
            {
                Console.CancelKeyPress -= CancelMigration;
            }
            return;

            void CancelMigration(object? sender, ConsoleCancelEventArgs eventArgs)
            {
                eventArgs.Cancel = true;
                canceled.Cancel();
            }
        }

        var builder = WebApplication.CreateBuilder(args);
        builder.Configuration.RejectFirebaseEmulatorConfiguration();
        builder.AddServiceDefaults();

        var authorization = RegisterAuthorization.Register(builder);

        // オプション設定
        builder.Services.Configure<TmdbOptions>(builder.Configuration.GetSection("Tmdb"));
        builder.Services.Configure<ImageRegistrationOptions>(builder.Configuration.GetSection("ImageRegistration"));
        builder.Services.Configure<ImageDownloadLimitsOptions>(builder.Configuration.GetSection("ImageDownloadLimits"));

        // CORS 設定を appsettings / 環境変数から読み込み登録
        builder.Services.AddConfiguredCors(builder.Configuration);

        // TMDB HTTP クライアント
        builder.Services.AddHttpClient<TmdbApiClient>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<TmdbOptions>>().Value;
            if (!string.IsNullOrWhiteSpace(options.BaseUrl))
            {
                client.BaseAddress = new Uri(options.BaseUrl);
            }
        });

        builder.Services.AddScoped<ImportExecutionContext>();
        if (authorization.ExecutionEnabled)
        {
            builder.Services.AddTransient<ImportExecutionAuthorization>();
            builder.Services.AddTransient<ImportCatalogWriteHandler>();
            // Entra のトークン取得も実行時認可ハンドラーの内側に置き、書込みを再送しない。
#pragma warning disable EXTEXP0001
            builder.Services.AddHttpClient("Catalog").RemoveAllResilienceHandlers()
#pragma warning restore EXTEXP0001
                .RemoveAllLoggers()
                .AddHttpMessageHandler<ImportCatalogWriteHandler>();
            builder.Services.AddMovieRegisterCatalogClient(builder.Configuration, builder.Environment, (services, client) =>
            {
                if (services.GetRequiredService<ImportExecutionContext>().Task is { } context)
                    client.DefaultRequestHeaders.Add(ImportTaskContext.HeaderName, context.ToString());
            });
        }

        // 画像ダウンロード用 HTTP クライアント
        builder.Services.Configure<ImageDownloadSecurityOptions>(builder.Configuration.GetSection("ImageDownloadSecurity"));
        builder.Services.AddHttpClient<IImageDownloader, HttpImageDownloader>()
            .ConfigurePrimaryHttpMessageHandler(sp => new SafeImageDownloadHandler(sp.GetRequiredService<IOptions<ImageDownloadSecurityOptions>>()));

        // サービス登録
        builder.Services.AddSingleton<IExternalMovieDataProvider, TmdbMovieDataProvider>();
        if (authorization.ExecutionEnabled)
        {
            builder.Services.AddScoped<IMovieRegistrationOrchestrator, MovieRegistrationOrchestrator>();
            builder.Services.AddScoped<IMovieImportApplicationService, MovieImportApplicationService>();
            builder.Services.AddScoped<BroadcastImportApplicationService>();
            builder.Services.AddHostedService<MovieImportBackgroundService>();
        }

        // マッパー登録
        builder.Services.AddScoped<ImportTaskMapper>();

        // インポートタスク関連サービス登録
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddOptions<ImportMaintenanceOptions>().BindConfiguration("ImportMaintenance")
            .Validate(options => options.HasValidIntervals(), "インポートの保守間隔の上限は、各処理の初期間隔以上かつタイマーの許容範囲内で指定してください。")
            .ValidateOnStart();
        builder.Services.AddSingleton<IMovieImportQueue, MovieImportQueue>();
        builder.Services.AddSingleton<IImportTaskRepository, ImportTaskRepository>();
        builder.Services.AddSingleton<ImportPayloadCleanupService>();
        builder.Services.AddHostedService<ImportPayloadCleanupService>(provider => provider.GetRequiredService<ImportPayloadCleanupService>());

        AddImportPersistence(builder.Services, builder.Configuration);

        authorization.ConfigureControllers(builder.Services.AddControllers().AddJsonOptions(options =>
            options.ConfigureMovieRegisterJsonOptions()));
        // OpenAPI の設定
        builder.Services.AddOpenApi();
        builder.Services.AddOpenApiDocumentWithBearer("MovieRegistry.Import.API");

        var app = builder.Build();

        await app.ApplyPendingMigrationsAsync<ImportTaskDbContext>();

        app.MapDefaultEndpoints();

        // HTTP リクエスト パイプラインの設定
        if (app.Environment.IsDevelopment() || System.Diagnostics.Debugger.IsAttached)
        {
            app.UseSwaggerUiWithRootRedirect();
        }

        app.UseHttpsRedirection();

        app.UseCors();

        app.UseAuthentication();
        app.UseAuthorization();

        app.MapControllers().Finally(authorization.ConfigureEndpoint);

        await app.RunAsync();
    }

    private static void AddImportPersistence(IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<PayloadStorageOptions>(configuration.GetSection("PayloadStorage"));
        services.AddSingleton<IPayloadFileStorage, LocalPayloadFileStorage>();

        var connectionString = configuration.GetConnectionString("ImportTasks")
            ?? configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException(
                "接続文字列が設定されていません。ConnectionStrings に 'ImportTasks' または 'DefaultConnection' を設定してください。");

        services.AddDbContextFactory<ImportTaskDbContext>(options => options.UseSqlServer(connectionString));
    }
}
