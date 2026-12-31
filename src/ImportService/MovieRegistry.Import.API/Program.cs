using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MovieCollector.Shared.Authorization;
using MovieRegistry.Import.API.Application.Background;
using MovieRegistry.Import.API.Application.Mappers;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Controllers;
using MovieRegistry.Import.API.Cli;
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
        if (args.FirstOrDefault() == ImportJobCommand.Command)
        {
            Environment.ExitCode = await ImportJobCommand.RunAsync(args[1..]);
            return;
        }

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

        builder.Services.AddConfiguredCors(builder.Configuration);
        AddImportPersistence(builder.Services, builder.Configuration);
        if (authorization.ExecutionEnabled)
            AddImportExecution(builder.Services, builder.Configuration, builder.Environment);
        builder.Services.AddScoped<ImportTaskMapper>();
        builder.Services.AddOptions<ImportMaintenanceOptions>().BindConfiguration("ImportMaintenance")
            .Validate(options => options.HasValidIntervals(), "インポートの保守間隔の上限は、各処理の初期間隔以上かつタイマーの許容範囲内で指定してください。")
            .ValidateOnStart();
        builder.Services.AddImportJobLaunching(builder.Configuration, builder.Environment, authorization.ExecutionEnabled);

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

    internal static void AddImportExecution(IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        if (!configuration.GetValue<bool>("MovieRegisterApi:UseInternalCatalog"))
            throw new InvalidOperationException("インポートの実行には内部カタログの設定が必要です。");
        RegisterAuthorization.GetRegisterCaller(configuration);

        // オプション設定
        services.Configure<TmdbOptions>(configuration.GetSection("Tmdb"));
        services.Configure<ImageRegistrationOptions>(configuration.GetSection("ImageRegistration"));
        services.Configure<ImageDownloadLimitsOptions>(configuration.GetSection("ImageDownloadLimits"));

        // TMDB HTTP クライアント
#pragma warning disable EXTEXP0001
        services.AddHttpClient<TmdbApiClient>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<TmdbOptions>>().Value;
            if (!string.IsNullOrWhiteSpace(options.BaseUrl))
            {
                client.BaseAddress = new Uri(options.BaseUrl);
            }
            client.Timeout = TimeSpan.FromSeconds(25);
        }).RemoveAllResilienceHandlers().RemoveAllLoggers()
            .AddHttpMessageHandler(() => new ImportRateLimitHandler());
#pragma warning restore EXTEXP0001

        services.AddScoped<ImportExecutionContext>();
        services.AddTransient<ImportExecutionAuthorization>();
        services.AddTransient<ImportCatalogWriteHandler>();
        // Entra のトークン取得も実行時認可ハンドラーの内側に置き、書込みを再送しない。
#pragma warning disable EXTEXP0001
        services.AddHttpClient("Catalog").RemoveAllResilienceHandlers()
#pragma warning restore EXTEXP0001
            .RemoveAllLoggers()
            .AddHttpMessageHandler<ImportCatalogWriteHandler>();
        services.AddMovieRegisterCatalogClient(configuration, environment, (services, client) =>
            {
                if (services.GetRequiredService<ImportExecutionContext>().Task is { } context)
                    client.DefaultRequestHeaders.Add(ImportTaskContext.HeaderName, context.ToString());
            }, (services, request) =>
            {
                if (services.GetRequiredService<ImportExecutionContext>().ItemIndex is { } index)
                    request.Headers.Add(ImportItemContext.HeaderName, index.ToString(System.Globalization.CultureInfo.InvariantCulture));
            });

        // 画像ダウンロード用 HTTP クライアント
        services.Configure<ImageDownloadSecurityOptions>(configuration.GetSection("ImageDownloadSecurity"));
        services.AddHttpClient<IImageDownloader, HttpImageDownloader>()
            .ConfigurePrimaryHttpMessageHandler(sp => new SafeImageDownloadHandler(sp.GetRequiredService<IOptions<ImageDownloadSecurityOptions>>()));

        // サービス登録
        services.AddSingleton<IExternalMovieDataProvider, TmdbMovieDataProvider>();
        services.AddScoped<IMovieRegistrationOrchestrator, MovieRegistrationOrchestrator>();
        services.AddScoped<IMovieImportApplicationService, MovieImportApplicationService>();
        services.AddScoped<BroadcastImportApplicationService>();

        services.AddSingleton<ImportJobExecutor>();
        services.AddScoped(provider => new ImportItemExecution(provider.GetRequiredService<ImportExecutionContext>(),
            provider.GetRequiredService<IImportTaskRepository>(), provider.GetRequiredService<IHttpClientFactory>()));
    }

    internal static void AddImportPersistence(IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<PayloadStorageOptions>(configuration.GetSection("PayloadStorage"));
        services.AddSingleton<IPayloadFileStorage, LocalPayloadFileStorage>();
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddSingleton<IImportTaskRepository, ImportTaskRepository>();
        services.AddSingleton<ImportPayloadCleanupService>();

        var connectionString = configuration.GetConnectionString("ImportTasks")
            ?? configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException(
                "接続文字列が設定されていません。ConnectionStrings に 'ImportTasks' または 'DefaultConnection' を設定してください。");

        services.AddDbContextFactory<ImportTaskDbContext>(options => options.UseSqlServer(connectionString));
    }
}
