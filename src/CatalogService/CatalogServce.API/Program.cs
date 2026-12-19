using System.Diagnostics;
using Azure.Storage.Blobs;
using MovieRegistry.ImageJobs;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.Background;
using MovieRegistry.Catalog.API.Application.FileStorage;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Domain;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieRegistry.Catalog.API.Infrastructures.Imdb;
using MovieRegistry.Catalog.API.Infrastructures.Tmdb;
using MovieRegistry.Catalog.API.Infrastructures.Wikidata;
using MovieRegistry.Catalog.API.Models;
using MovieRegistry.Catalog.API.Controllers;
using MovieRegistry.Catalog.API.Controllers.InternalCatalog;
using MovieRegistry.Catalog.API.Cli;

namespace MovieRegistry.Catalog.API;

public partial class Program
{
    /// <summary>カタログ API または同期ジョブを起動します。</summary>
    public static async Task<int> Main(string[] args)
    {
        if (args is [CatalogSyncJob.Command, ..])
        {
            return await CatalogSyncJob.RunAsync(args[1..]);
        }

        var startupTimestamp = Stopwatch.GetTimestamp();
        var builder = WebApplication.CreateBuilder(args);
        builder.Configuration.RejectFirebaseEmulatorConfiguration();
        builder.AddServiceDefaults();

        // Add services to the container.

        var controllers = builder.Services.AddControllers(options => options.Filters.Add<CatalogExceptionResponseFilter>()).AddJsonOptions(options =>
        {
            options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
        });

        CollectorAuthorization.Register(builder);
        controllers.AddInternalCatalog(builder.Configuration, builder.Environment);

        // Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
        builder.Services.AddOpenApi();
        builder.Services.AddOpenApiDocumentWithBearer("CatalogServce.API");

        // CORS設定をappsettingsから読み込み登録
        builder.Services.AddConfiguredCors(builder.Configuration);

        // Dependency Injections
        RegisterServices(builder);

        var app = builder.Build();

        var migrationTimestamp = Stopwatch.GetTimestamp();
        await app.ApplyPendingMigrationsAsync<MovieDbContext>();
        var migrationDuration = Stopwatch.GetElapsedTime(migrationTimestamp);

        app.MapDefaultEndpoints();

        // Configure the HTTP request pipeline.
        if (app.Environment.IsDevelopment())
        {
            app.UseSwaggerUiWithRootRedirect();
        }

        app.UseHttpsRedirection();

        app.UseCors();

        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();

        // ルートに付くメタデータを確定してから認可を検査し、選択した認証モードを適用する。
        app.MapControllers().Finally(CollectorAuthorization.ConfigureEndpoint);

        app.Lifetime.ApplicationStarted.Register(() => app.Logger.LogInformation(
            "カタログ API の起動が完了しました。起動 {StartupMilliseconds:F0} ms、マイグレーション処理 {MigrationMilliseconds:F0} ms",
            Stopwatch.GetElapsedTime(startupTimestamp).TotalMilliseconds, migrationDuration.TotalMilliseconds));

        await app.RunAsync();
        return 0;
    }

    private static void RegisterServices(WebApplicationBuilder builder)
    {
        RegisterSyncServices(builder);
        RegisterRepositories(builder.Services);
        RegisterApplicationServices(builder.Services, builder.Configuration);
        RegisterMappers(builder.Services);

        builder.Services.AddHostedService<TmdbReviewScorePollingService>();
        builder.Services.AddHostedService<ImdbReviewScorePollingService>();
        builder.Services.AddHostedService<WikidataLinkPollingService>();
        builder.Services.AddHostedService<MovieWatchProviderPollingService>();
        builder.Services.AddHostedService<MovieWatchProviderRegistrationWorker>();
    }

    internal static void RegisterSyncServices(IHostApplicationBuilder builder)
    {
        var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
        builder.Services.AddDbContext<MovieDbContext>(options => options.UseSqlServer(connectionString));

        // Redis 接続文字列が設定されている場合は Redis キャッシュ、未設定の場合はインメモリキャッシュを使用
        var redisConnectionString = builder.Configuration.GetConnectionString("Redis");
        if (!string.IsNullOrWhiteSpace(redisConnectionString))
        {
            builder.Services.AddStackExchangeRedisCache(options =>
            {
                options.Configuration = redisConnectionString;
                options.InstanceName = "MovieCollector:";
            });
        }
        else
        {
            builder.Services.AddDistributedMemoryCache();
        }

        // キャッシュ設定を DI コンテナに登録し、起動時にバリデーションを実施する
        builder.Services
            .AddOptions<CacheOptions>()
            .Bind(builder.Configuration.GetSection("Cache"))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // レビュースコア取り込みの設定。不正値は正規化プロパティで既定値へフォールバックするため
        // 起動時バリデーションは行わない
        builder.Services
            .AddOptions<TmdbReviewScoreOptions>()
            .Configure(options => options.LoadFrom(builder.Configuration.GetSection("TmdbReviewScore")));

        builder.Services
            .AddOptions<ImdbReviewScoreOptions>()
            .Configure(options => options.LoadFrom(builder.Configuration.GetSection("ImdbReviewScore")));

        builder.Services
            .AddOptions<WikidataLinkOptions>()
            .Configure(options => options.LoadFrom(builder.Configuration.GetSection("WikidataLink")));

        // 配信情報取り込みの設定。不正値は警告ログを出したうえで既定値へフォールバックする
        builder.Services
            .AddOptions<MovieWatchProviderOptions>()
            .Configure<ILogger<MovieWatchProviderOptions>>((options, logger) =>
                options.LoadFrom(builder.Configuration.GetSection("MovieWatchProvider"), logger));

        var services = builder.Services;
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IMovieCacheService, MovieCacheService>();
        services.AddScoped<IPersonCacheService, PersonCacheService>();
        services.AddScoped<IMovieReviewScoreRepository, MovieReviewScoreRepository>();
        services.AddScoped<IMovieWatchProviderRepository, MovieWatchProviderRepository>();
        services.AddScoped<IExternalLinkRepository, ExternalLinkRepository>();

        // レビュースコアの取り込み（TMDB / IMDb）
        services.AddHttpClient<ITmdbReviewScoreApiClient, TmdbReviewScoreApiClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<ITmdbReviewScoreService, TmdbReviewScoreService>();

        // IMDb のスコアは公開 API がないため、公式データセット（title.ratings.tsv.gz）を取得して反映する。
        // HttpClient.Timeout は ResponseHeadersRead では本文の読み取りに効かないため無効化し、
        // ダウンロードと解析の時間上限はクライアント側（ImdbReviewScore:DatasetTimeout）で一元管理する
        services.AddHttpClient<IImdbRatingsDatasetClient, ImdbRatingsDatasetClient>(client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        });
        services.AddScoped<IImdbReviewScoreService, ImdbReviewScoreService>();

        // Wikidata 経由の外部リンク取り込み（Wikipedia / allcinema / AllMovie / Rotten Tomatoes / Metacritic）。
        // 本文を含むタイムアウトと Retry-After に従う再試行は、Wikidata クライアントで管理する。
#pragma warning disable EXTEXP0001
        services.AddHttpClient<IWikidataSparqlClient, WikidataSparqlClient>(client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        }).RemoveAllResilienceHandlers();
#pragma warning restore EXTEXP0001
        services.AddScoped<IWikidataLinkSyncService, WikidataLinkSyncService>();

        // TMDB からの配信情報の取り込み（定期取り込みと登録時取得）
        services.AddHttpClient<IMovieWatchProviderApiClient, MovieWatchProviderApiClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddScoped<IMovieWatchProviderSyncService, MovieWatchProviderSyncService>();
    }

    private static void RegisterApplicationServices(IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IMovieBroadcastService, MovieBroadcastService>();
        services.AddScoped<BroadcastImportService>();
        services.AddHttpClient<TmdbService>();
        services.AddSingleton<CountryInfoProvider>();
        services.AddScoped<IGenreService, GenreService>();
        services.AddScoped<IPersonsService, PersonsService>();
        services.AddScoped<ITagService, TagService>();
        services.AddScoped<ISeriesService, SeriesService>();
        services.AddScoped<MovieService>();
        services.AddScoped<IMovieService>(provider => provider.GetRequiredService<MovieService>());
        services.AddScoped<IProductionCompanyService, ProductionCompanyService>();
        services.AddScoped<IUserMovieOwnershipService, UserMovieOwnershipService>();
        services.AddScoped<UserMovieMemoService>();
        services.AddScoped<IUserMovieWishlistService, UserMovieWishlistService>();
        services.AddScoped<IUserMovieReviewService, UserMovieReviewService>();
        services.AddScoped<IUserPersonReviewService, UserPersonReviewService>();
        services.AddScoped<IUserDashboardService, UserDashboardService>();
        services.AddScoped<ILegacyUserDataOwnerResolver, LegacyUserDataOwnerResolver>();

        // 登録時取得のキューはプロセス全体で 1 つのため、シングルトンで登録する
        services.AddSingleton<IMovieWatchProviderQueue, MovieWatchProviderQueue>();

        // ImageService を DI 登録する
        services.AddScoped<IImageService, ImageService>();
        services.AddHttpContextAccessor();
        services.Configure<ImageJobOptions>(configuration.GetSection("ImageJobs"));
        services.AddScoped<IImageUploadDispatcher, BlobImageUploadDispatcher>();
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddConcurrencyLimiter(ImageUploadLimits.PolicyName, limiter =>
            {
                limiter.PermitLimit = ImageUploadLimits.MaxConcurrentUploads;
                limiter.QueueLimit = 0;
            });
        });

        // Azure Blob Storage 接続文字列が設定されている場合は BlobStorageService を使用する
        // 未設定の場合は LocalFileStorageService をフォールバックとして登録する
        var blobConnectionString = configuration["BlobStorage:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(blobConnectionString))
        {
            // Azurite との互換性のため API バージョンを固定する
            var blobClientOptions = new BlobClientOptions(BlobClientOptions.ServiceVersion.V2024_08_04);
            services.AddSingleton(_ => new BlobServiceClient(blobConnectionString, blobClientOptions));
            services.AddScoped<IFileStorageService>(provider => new ImagePipelineFileStorageService(
                ActivatorUtilities.CreateInstance<BlobStorageService>(provider), provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ImageJobOptions>>()));
        }
        else
        {
            services.AddScoped<IFileStorageService>(provider => new ImagePipelineFileStorageService(
                ActivatorUtilities.CreateInstance<LocalFileStorageService>(provider), provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ImageJobOptions>>()));
        }
    }

    private static void RegisterMappers(IServiceCollection services)
    {
        services.AddScoped<MovieMapper>();
        services.AddScoped<MovieWatchProviderResolver>();
        services.AddScoped<PersonMapper>();
        services.AddScoped<GenreMapper>();
        services.AddScoped<TagMapper>();
        services.AddScoped<SeriesMapper>();
        services.AddScoped<ProductionCompanyMapper>();
        services.AddScoped<UserMovieOwnershipMapper>();
        services.AddScoped<UserMovieWishlistMapper>();
        services.AddScoped<UserMovieReviewMapper>();
        services.AddScoped<UserPersonReviewMapper>();
    }

    private static void RegisterRepositories(IServiceCollection services)
    {
        services.AddScoped<MovieRepository>();
        services.AddScoped<GenreRepository>();
        services.AddScoped<IPersonsRepository, PersonsRepository>();
        services.AddScoped<TagRepository>();
        services.AddScoped<ISeriesRepository, SeriesRepository>();
        services.AddScoped<IMovieRepository, MovieRepository>();
        services.AddScoped<ProductionCompanyRepository>();
        services.AddScoped<IUserMovieOwnershipRepository, UserMovieOwnershipRepository>();
        services.AddScoped<ILegacyUserDataOwnerRepository, LegacyUserDataOwnerRepository>();
        services.AddScoped<IUserMovieWishlistRepository, UserMovieWishlistRepository>();
        services.AddScoped<IUserMovieReviewRepository, UserMovieReviewRepository>();
        services.AddScoped<IUserPersonReviewRepository, UserPersonReviewRepository>();
    }
}

