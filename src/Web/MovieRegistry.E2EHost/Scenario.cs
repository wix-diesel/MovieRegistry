using System.Net.Http.Headers;
using UserManager.Cosmos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MovieRegistry.Catalog.API.Application.FileStorage;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Infrastructures;
using MovieRegister.MovieRegisterApi;
using MovieRegister.Services;
using UserManager.API.Application.Interfaces;
using UserManager.API.Infrastructures.Repository;
using UserManager.API.Domain.Entities;
using UserEntity = UserManager.API.Domain.Entities.User;

namespace MovieRegistry.E2EHost;

internal sealed class Scenario : IAsyncDisposable
{
    internal const string RegisterCaller = "22222222-2222-2222-2222-222222222222";
    private const string CollectorCaller = "55555555-5555-5555-5555-555555555555";
    internal const string FirebaseIssuer = "https://securetoken.google.com/" + EmulatorAuthentication.ProjectId;

    private static Dictionary<string, string?> EntraSettings(string permission, string caller) => new()
    {
        ["EntraM2M:Instance"] = "https://login.microsoftonline.com/",
        ["EntraM2M:TenantId"] = "11111111-1111-1111-1111-111111111111",
        ["EntraM2M:ResourceClientId"] = "33333333-3333-3333-3333-333333333333",
        ["EntraM2M:Audience"] = "33333333-3333-3333-3333-333333333333",
        ["EntraM2M:TokenVersion"] = "2.0",
        ["EntraM2M:ValidIssuer"] = "https://login.microsoftonline.com/11111111-1111-1111-1111-111111111111/v2.0",
        ["EntraM2M:RequiredIdtyp"] = "app",
        [$"EntraM2M:PermissionClientAllowlist:{permission}:0"] = caller
    };

    internal string Id { get; } = Guid.NewGuid().ToString("N");
    internal TestImages Images { get; }
    internal Dictionary<string, TestUser> Users { get; } = new()
    {
        ["reader"] = new(Guid.Parse("00000000-0000-0000-0000-000000000001"), "User", "Reader"),
        ["other"] = new(Guid.Parse("00000000-0000-0000-0000-000000000002"), "User", "Other"),
        ["writer"] = new(Guid.Parse("00000000-0000-0000-0000-000000000003"), "Writer", "Writer"),
        ["admin"] = new(Guid.Parse("00000000-0000-0000-0000-000000000004"), "Admin", "Admin"),
        ["newUser"] = new(Guid.Parse("00000000-0000-0000-0000-000000000005"), "User", "New User"),
        ["noRole"] = new(Guid.Parse("00000000-0000-0000-0000-000000000006"), "None", "No Role"),
    };
    internal ApiFactory<MovieRegistry.Catalog.API.Program> Collector { get; }
    internal ApiFactory<UserManager.API.Program> UserManager { get; }
    internal ApiFactory<MovieRegistry.Import.API.Program> Register { get; }
    internal HttpClient CollectorClient { get; }
    internal HttpClient UserClient { get; }
    internal HttpClient RegisterClient { get; }
    internal long MovieId { get; private set; }
    internal long SecondMovieId { get; private set; }
    internal long PersonId { get; private set; }
    internal int SeriesId { get; private set; }
    internal long TagId { get; private set; }
    private readonly string payloadRoot = Path.Combine(Path.GetTempPath(), "movie-registry-e2e", Guid.NewGuid().ToString("N"));

    private readonly Microsoft.Azure.Cosmos.Container state;

    internal Scenario(string sourceRoot, bool emulator, bool friendsEnabled, Microsoft.Azure.Cosmos.Container state)
    {
        this.state = state;
        Images = new TestImages(Id);
        var collectorSettings = EntraSettings(ApplicationPermissions.CatalogImport, RegisterCaller);
        collectorSettings["Friends:Enabled"] = friendsEnabled.ToString();
        collectorSettings["InternalCatalog:Enabled"] = "true";
        collectorSettings["EntraM2M:HumanTaskCallerClientIds:0"] = RegisterCaller;
        collectorSettings["M2MClients:ImportTaskAuthorization:BaseUrl"] = "https://localhost/internal/v1/import-authorization/";
        collectorSettings["M2MClients:ImportTaskAuthorization:TenantId"] = "11111111-1111-1111-1111-111111111111";
        collectorSettings["M2MClients:ImportTaskAuthorization:ClientId"] = CollectorCaller;
        collectorSettings["M2MClients:ImportTaskAuthorization:ClientSecret"] = "fixture-only";
        collectorSettings["M2MClients:ImportTaskAuthorization:Scope"] = "api://register/.default";
        var registerSettings = EntraSettings(ApplicationPermissions.ImportTaskVerify, CollectorCaller);
        registerSettings["MovieRegisterApi:UseInternalCatalog"] = "true";
        registerSettings["Tmdb:BaseUrl"] = "https://tmdb.test/3/";
        registerSettings["M2MClients:Catalog:BaseUrl"] = "https://localhost/internal/v1/catalog/";
        registerSettings["M2MClients:Catalog:TenantId"] = "11111111-1111-1111-1111-111111111111";
        registerSettings["M2MClients:Catalog:ClientId"] = RegisterCaller;
        registerSettings["M2MClients:Catalog:ClientSecret"] = "fixture-only";
        registerSettings["M2MClients:Catalog:Scope"] = "api://33333333-3333-3333-3333-333333333333/.default";
        Collector = new(Path.Combine(sourceRoot, "CatalogService", "CatalogServce.API"), services =>
        {
            TestDatabase.Replace<MovieDbContext>(services);
            foreach (var descriptor in services.Where(d => d.ServiceType == typeof(IHostedService) &&
                d.ImplementationType?.Assembly == typeof(MovieRegistry.Catalog.API.Program).Assembly).ToArray())
                services.Remove(descriptor);
            services.RemoveAll<IFileStorageService>();
            services.AddSingleton<IFileStorageService>(Images);
            services.RemoveAll<MovieRegistry.Catalog.API.Application.Interfaces.IImageUploadDispatcher>();
            services.AddScoped<MovieRegistry.Catalog.API.Application.Interfaces.IImageUploadDispatcher, TestImageDispatcher>();
            TestAuthorizationTransport.Register(services, () => UserClient!);
            services.AddHttpClient("ImportTaskAuthorization")
                .ConfigurePrimaryHttpMessageHandler(() => new TestImportTaskTransport())
                .ConfigureAdditionalHttpMessageHandlers((handlers, _) => handlers.Clear());
        }, emulator, collectorSettings);
        CollectorClient = Collector.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        UserManager = new(Path.Combine(sourceRoot, "UserManager/UserManager.API"), services =>
        {
            services.AddSingleton(new CosmosStateStore(state));
            services.AddSingleton<IFirebaseUserAdmin, TestFirebaseAdmin>();
            services.RemoveAll<IThumbnailStorageService>();
            services.AddSingleton<IThumbnailStorageService>(Images);
        }, emulator, new Dictionary<string, string?>
        {
            ["Friends:Enabled"] = friendsEnabled.ToString(),
            ["Friends:CatalogClientId"] = CollectorCaller,
            ["FirebaseAdmin:Enabled"] = "true",
            ["FirebaseAdmin:CredentialSource"] = "ServiceAccountFile",
            ["FirebaseAdmin:CredentialFile"] = Path.Combine(Path.GetTempPath(), "unused-e2e-credential.json"),
            ["AdminInvitations:PublicOrigin"] = "https://ui.example.test"
        });
        UserClient = UserManager.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        Register = new(Path.Combine(sourceRoot, "ImportService", "MovieRegistry.Import.API"), services =>
        {
            TestDatabase.Replace<ImportTaskDbContext>(services);
            services.RemoveAll<IExternalMovieDataProvider>();
            services.AddSingleton<IExternalMovieDataProvider, TestMovieProvider>();
            services.AddHttpClient<MovieRegister.Tmdb.TmdbApiClient>()
                .ConfigurePrimaryHttpMessageHandler(() => new TestTmdbMovieTransport());
            // 署名付きの Register 専用 caller と二重照会は .NET の HTTP 結合テストで確認する。
            TestAuthorizationTransport.Register(services);
            services.AddKeyedSingleton<IEntraIdTokenProvider, TestCatalogTokenProvider>("Catalog");
            services.AddHttpClient("Catalog")
                .ConfigurePrimaryHttpMessageHandler(() => Collector.Server.CreateHandler());
            services.Configure<MovieRegistry.Import.API.Application.Services.PayloadStorageOptions>(options => options.BasePath = payloadRoot);
        }, settings: registerSettings);
        RegisterClient = Register.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
    }

    internal async Task InitializeAsync()
    {
        await TestDatabase.CreateAsync<MovieDbContext>(Collector.Services);
        await TestDatabase.CreateAsync<ImportTaskDbContext>(Register.Services);
        await using (var scope = UserManager.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<UserDataSession>();
            foreach (var (key, user) in Users.Where(entry => entry.Key is not ("newUser" or "noRole")))
            {
                db.Users.Add(new UserEntity
                {
                    UserId = user.Id, UserName = user.Name,
                    Email = $"{user.Id}@example.test", Role = user.Role, Status = "Active",
                });
                db.UserIdentities.Add(new UserIdentity
                {
                    UserId = user.Id, IdentityProvider = "Firebase", Issuer = FirebaseIssuer, ExternalUserId = user.Id.ToString(),
                });
                db.ClaimsSyncStates.Add(new ClaimsSyncState
                {
                    UserId = user.Id, DesiredVersion = 1, SyncedVersion = 1, PendingActions = ClaimsSyncActions.None,
                    Status = ClaimsSyncStatuses.Synced,
                });
            }
            await db.SaveChangesAsync();
        }
        await using (var scope = Collector.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            var person = new Person { Name = "E2E出演者", EnglishName = "E2E Actor", Biography = "テスト用の人物" };
            var series = new Series { Name = "E2Eシリーズ", Description = "テスト用シリーズ" };
            var tag = new Tag { Name = "E2E映画タグ", Kind = TagKind.Movie };
            var personTag = new Tag { Name = "E2E人物タグ", Kind = TagKind.Person };
            person.Tags.Add(personTag);
            var movies = Enumerable.Range(1, 55).Select(index => new Movie
            {
                Title = $"E2E作品 {index:000}", OriginalTitle = $"E2E Movie {index:000}",
                Overview = $"あらすじ {index}", ReleasedDate = new DateOnly(2000 + index % 25, 1, 1), Runtime = 100 + index,
                CreatedAt = DateTime.UtcNow.AddDays(-index),
            }).ToArray();
            var first = movies[0];
            first.Series.Add(series);
            first.Tags.Add(tag);
            first.Credits.Add(new MovieCredit { Person = person, Role = CreditRole.Cast, CharacterName = "主人公" });
            first.ExternalIds.Add(new ExternalServiceId { Provider = ExternalProvider.Tmdb, ExternalId = "1001" });
            first.ExternalIds.Add(new ExternalServiceId { Provider = ExternalProvider.Imdb, ExternalId = "tt0001001" });
            first.ExternalReviewScores.Add(new MovieReviewScore { Provider = ExternalProvider.Tmdb, Score = 8.2m, VoteCount = 1234, FetchedAt = DateTime.UtcNow });
            first.ExternalReviewScores.Add(new MovieReviewScore { Provider = ExternalProvider.Imdb, Score = 7.8m, VoteCount = 5678, FetchedAt = DateTime.UtcNow });
            first.WatchProviders.Add(new MovieWatchProvider { OfferType = "flatrate", TmdbProviderId = 8, ProviderName = "Netflix", DisplayPriority = 1 });
            first.WatchProviderState = new MovieWatchProviderState { AttemptedAt = DateTime.UtcNow, FetchedAt = DateTime.UtcNow, WatchPageUrl = "https://www.themoviedb.org/movie/1001/watch?locale=JP" };
            db.Movies.AddRange(movies);
            await db.SaveChangesAsync();
            MovieId = first.Id;
            SecondMovieId = movies[1].Id;
            PersonId = person.Id;
            SeriesId = series.Id;
            TagId = tag.Id;
        }
    }

    internal object Describe() => new { scenarioId = Id, users = Users, movieId = MovieId,
        secondMovieId = SecondMovieId, personId = PersonId, seriesId = SeriesId, tagId = TagId };

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        RegisterClient.Dispose(); UserClient.Dispose(); CollectorClient.Dispose();
        await Register.DisposeAsync(); await UserManager.DisposeAsync(); await Collector.DisposeAsync();
        await state.DeleteContainerAsync();
        if (Directory.Exists(payloadRoot)) Directory.Delete(payloadRoot, true);
    }
}

internal sealed record TestUser(Guid Id, string Role, string Name);
