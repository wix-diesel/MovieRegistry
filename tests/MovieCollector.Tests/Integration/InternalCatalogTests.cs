using MovieCollector.Shared.Authorization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotNext;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Controllers.InternalCatalog;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Tests.Authorization;
using CatalogProgram = MovieRegistry.Catalog.API.Program;

namespace MovieCollector.Tests.Integration;

/// <summary>本番コントローラ・認可・サービス・SQLite を通して内部カタログの境界を検証する。</summary>
public sealed partial class InternalCatalogTests(FirebaseTestKeys keys) : IClassFixture<FirebaseTestKeys>
{
    private const string Prefix = "/internal/v1/catalog/";
    private const string Tenant = "4dd986b4-0282-4602-bac9-6f28bdc991ab";
    private const string Resource = "887cbcb6-89ce-4393-b480-3d8438c035c3";
    private const string Caller = "a5ee0913-249e-412f-876a-35dad515db2a";
    private const string Issuer = "https://login.microsoftonline.com/" + Tenant + "/v2.0";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>設計に列挙された全十四操作。</summary>
    public static IEnumerable<object?[]> Operations =>
    [
        [ "GET", "genres/search", null, 200 ], [ "POST", "genres", "\"test\"", 201 ],
        [ "POST", "genres/bulk", "[\"test\"]", 200 ],
        [ "GET", "series", null, 200 ], [ "POST", "series", "{\"name\":\"test\"}", 201 ],
        [ "GET", "persons/search", null, 200 ], [ "POST", "persons", "{\"name\":\"test\"}", 201 ],
        [ "POST", "persons/bulk", "[{\"name\":\"test\"}]", 200 ],
        [ "GET", "production-companies", null, 200 ], [ "POST", "production-companies", "\"test\"", 201 ],
        [ "POST", "production-companies/bulk", "[\"test\"]", 200 ],
        [ "GET", "tags", null, 200 ], [ "POST", "tags", "\"test\"", 201 ],
        [ "POST", "tags/bulk", "[\"test\"]", 200 ]
    ];

    /// <summary>許可 CCF 相当の署名 token はすべての操作に到達し、登録結果を保存する。</summary>
    [Theory]
    [MemberData(nameof(Operations))]
    public async Task AllowedApplicationCanUseEveryOperation(string method, string path, string? body, int status)
    {
        using var host = CreateHost();
        if (method == "GET")
        {
            using var scope = host.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            switch (path)
            {
                case "genres/search": db.Genres.Add(new Genre { Name = "test" }); break;
                case "series": db.Series.Add(new Series { Name = "test" }); break;
                case "persons/search": db.Persons.Add(new Person { Name = "test" }); break;
                case "production-companies": db.ProductionCompanies.Add(new ProductionCompany { Name = "test" }); break;
                case "tags": db.Tags.Add(new Tag { Name = "test", Kind = TagKind.Movie }); break;
            }
            await db.SaveChangesAsync(Ct);
        }
        using var response = await Send(host.Client, method, Prefix + path, body, Token());
        Assert.Equal(status, (int)response.StatusCode);
        var json = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains("test", json);
        AssertNoPersonalFields(JsonNode.Parse(json)!);
        if (method == "POST")
        {
            using var scope = host.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            var count = path.Split('/')[0] switch
            {
                "genres" => await db.Genres.CountAsync(Ct),
                "series" => await db.Series.CountAsync(Ct),
                "persons" => await db.Persons.CountAsync(Ct),
                "production-companies" => await db.ProductionCompanies.CountAsync(Ct),
                _ => await db.Tags.CountAsync(Ct)
            };
            Assert.Equal(1, count);
        }
    }

    /// <summary>Firebase、人間 Admin、別 permission、別 caller、未認証を全操作で拒否する。</summary>
    [Theory]
    [InlineData("firebase", 401)]
    [InlineData("legacy-admin", 403)]
    [InlineData("permission", 403)]
    [InlineData("caller", 403)]
    [InlineData("anonymous", 401)]
    public async Task UnauthorizedCallersCannotUseAnyOperation(string scenario, int status)
    {
        using var host = CreateHost();
        var token = scenario switch
        {
            "firebase" => Token(firebase: true),
            "legacy-admin" => Token(permission: "Admin"),
            "permission" => Token(permission: ApplicationPermissions.UserAuthorizationCheck),
            "caller" => Token(caller: Resource),
            _ => null
        };
        foreach (var row in Operations)
        {
            using var response = await Send(host.Client, (string)row[0]!, Prefix + row[1], (string?)row[2], token);
            Assert.Equal(status, (int)response.StatusCode);
        }
        foreach (var path in new[] { "persons/tmdb-ids?ids=1", "persons/legacy-tmdb-person?name=test", "broadcast-imports/movie?movieId=1" })
        {
            using var response = await Send(host.Client, "GET", Prefix + path, null, token);
            Assert.Equal(status, (int)response.StatusCode);
        }
        using var broadcast = await Send(host.Client, "POST", Prefix + "broadcast-imports", "[]", token);
        Assert.Equal(status, (int)broadcast.StatusCode);
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        Assert.Empty(await db.Persons.ToListAsync(Ct));
        Assert.Empty(await db.Genres.ToListAsync(Ct));
        Assert.Empty(await db.Series.ToListAsync(Ct));
        Assert.Empty(await db.Tags.ToListAsync(Ct));
        Assert.Empty(await db.ProductionCompanies.ToListAsync(Ct));
    }

    /// <summary>bulk の空・過大・null 要素を HTTP で拒否し、部分登録を残さない。</summary>
    [Theory]
    [InlineData("genres")]
    [InlineData("persons")]
    [InlineData("production-companies")]
    [InlineData("tags")]
    public async Task BulkLimitsRejectInvalidBatchesBeforeSaving(string resource)
    {
        using var host = CreateHost();
        object Item(int index) => resource == "persons" ? new { name = $"test-{index}" } : $"test-{index}";
        foreach (var body in new[] { "[]", "null", "[null]", "[\" \"]", JsonSerializer.Serialize(Enumerable.Range(0, 101).Select(Item)) })
        {
            using var response = await Send(host.Client, "POST", Prefix + resource + "/bulk", body, Token());
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        using var success = await Send(host.Client, "POST", Prefix + resource + "/bulk",
            JsonSerializer.Serialize(Enumerable.Range(0, 100).Select(Item)), Token());
        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
        Assert.Equal(100, JsonNode.Parse(await success.Content.ReadAsStringAsync(Ct))!.AsArray().Count);
    }

    /// <summary>個人条件、評価ソート、不正ページ件数、重複 query を拒否する。</summary>
    [Theory]
    [InlineData("persons/search?userId=00000000-0000-0000-0000-000000000001")]
    [InlineData("persons/search?ownedOnly=false")]
    [InlineData("persons/search?wishlistOnly=true")]
    [InlineData("persons/search?sortBy=reviewScore")]
    [InlineData("persons/search?take=0")]
    [InlineData("persons/search?take=101")]
    [InlineData("persons/search?skip=-1")]
    [InlineData("persons/search?take=1&take=2")]
    [InlineData("persons/tmdb-ids?ids=1&ids=2")]
    [InlineData("persons/tmdb-ids?ids=1,0")]
    [InlineData("persons/tmdb-ids?ids=2147483648")]
    [InlineData("persons/tmdb-ids?ids=1,")]
    [InlineData("persons/legacy-tmdb-person?name=%20")]
    [InlineData("persons/legacy-tmdb-person?name=test&userId=1")]
    [InlineData("genres/search?UserId=1")]
    [InlineData("series?ownedOnly=true")]
    [InlineData("production-companies?wishlistOnly=true")]
    [InlineData("tags?kind=User")]
    [InlineData("tags?kind=2")]
    public async Task SearchRejectsPersonalAndInvalidParameters(string path)
    {
        using var host = CreateHost();
        using var response = await Send(host.Client, "GET", Prefix + path, null, Token());
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>個人フィールドと映画の個人装飾を JSON 入力から排除する。</summary>
    [Theory]
    [InlineData("persons", "{\"name\":\"test\",\"userId\":\"private\"}")]
    [InlineData("persons", "{\"name\":\"test\",\"reviewScore\":10}")]
    [InlineData("persons/bulk", "[{\"name\":\"test\",\"wishlist\":true}]")]
    [InlineData("series", "{\"name\":\"test\",\"movies\":[{\"owned\":true}]}")]
    [InlineData("series", "{\"name\":\"test\",\"id\":1}")]
    public async Task WriteContractsRejectPersonalFields(string path, string body)
    {
        using var host = CreateHost();
        using var response = await Send(host.Client, "POST", Prefix + path, body, Token());
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>共有二種のタグだけを GET・単件・bulk の全操作で扱う。</summary>
    [Theory]
    [InlineData("Movie")]
    [InlineData("Person")]
    public async Task SharedTagKindsAreSupportedAcrossAllOperations(string kind)
    {
        using var host = CreateHost();
        foreach (var (method, path, body, status) in new[]
        {
            ("POST", "tags?kind=" + kind, "\"test-single\"", 201),
            ("POST", "tags/bulk?kind=" + kind, "[\"test-bulk\"]", 200),
            ("GET", "tags?kind=" + kind, (string?)null, 200)
        })
        {
            using var response = await Send(host.Client, method, Prefix + path, body, Token());
            Assert.Equal(status, (int)response.StatusCode);
            Assert.Contains(kind, await response.Content.ReadAsStringAsync(Ct));
        }
        foreach (var (path, body) in new[] { ("tags?kind=User", "\"test\""), ("tags/bulk?kind=User", "[\"test\"]") })
        {
            using var response = await Send(host.Client, "POST", Prefix + path, body, Token());
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        using var scope = host.Factory.Services.CreateScope();
        Assert.Equal(2, await scope.ServiceProvider.GetRequiredService<MovieDbContext>().Tags.CountAsync(Ct));
    }

    /// <summary>公開シリーズ DTO に映画の個人装飾が入っても内部応答へ転送しない。</summary>
    [Fact]
    public async Task SeriesProjectionCannotExposeDecoratedMovies()
    {
        var service = new Mock<ISeriesService>(MockBehavior.Strict);
        service.Setup(value => value.GetSeriesAsync()).ReturnsAsync(Result.FromValue(new List<SeriesDTO>
        {
            new() { Id = 1, Name = "test", Movies = [new MovieSummaryDto { Title = "private" }] }
        }));
        using var host = CreateHost(services => { services.RemoveAll<ISeriesService>(); services.AddSingleton(service.Object); });
        using var response = await Send(host.Client, "GET", Prefix + "series", null, Token());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("private", json);
        AssertNoPersonalFields(JsonNode.Parse(json)!);
    }

    /// <summary>検索は常に userId なしで既存 Service を呼び、応答を専用 DTO に投影する。</summary>
    [Fact]
    public async Task SearchNeverPassesApplicationSubjectAsUserId()
    {
        var service = new Mock<IPersonsService>(MockBehavior.Strict);
        var list = new PersonsListDto { TotalResults = 1, Results = [new PersonSummaryDto { Id = 1, Name = "test" }] };
        service.Setup(value => value.GetPersonsAsync(0, 50, null, null, null, null)).ReturnsAsync(Result.FromValue(list));
        service.Setup(value => value.SearchPersonsByNameAsync("test", 0, 100, "name", "asc", null, null)).ReturnsAsync(Result.FromValue(list));
        using var host = CreateHost(services =>
        {
            services.RemoveAll<IPersonsService>();
            services.AddSingleton(service.Object);
        });
        foreach (var path in new[] { "persons/search", "persons/search?query=test&take=100&sortBy=name&sortOrder=asc" })
        {
            using var response = await Send(host.Client, "GET", Prefix + path, null, Token());
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            AssertNoPersonalFields(JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!);
        }
        service.VerifyAll();
    }

    /// <summary>DB 障害の例外詳細を内部クライアントへ漏らさず 503 にする。</summary>
    [Fact]
    public async Task ServiceFailureReturnsSafeUnavailableResponse()
    {
        var service = new Mock<IGenreService>();
        service.Setup(value => value.SearchGenreDTOsAsync(null))
            .ReturnsAsync(Result.FromException<List<GenreDTO>>(new InvalidOperationException("secret-connection")));
        using var host = CreateHost(services => { services.RemoveAll<IGenreService>(); services.AddSingleton(service.Object); });
        using var response = await Send(host.Client, "GET", Prefix + "genres/search", null, Token());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("secret-connection", await response.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>列挙外の API は増えず、全内部操作に単独の M2M policy が付く。</summary>
    [Theory]
    [InlineData("Testing")]
    [InlineData("Production")]
    public async Task RuntimeRoutesMatchMinimalCatalogContract(string environment)
    {
        using var host = CreateHost(environment: environment);
        var endpoints = host.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>().Where(endpoint => endpoint.RoutePattern.RawText!.StartsWith("internal/", StringComparison.Ordinal)).ToList();
        var expected = Operations.Select(row => row[0] + " " + Prefix.TrimStart('/') + row[1])
            .Concat(MovieOperations.Select(row => row[0] + " " + Prefix.TrimStart('/') + row[1]))
            .Concat(new[] { "GET internal/v1/catalog/persons/tmdb-ids", "GET internal/v1/catalog/persons/legacy-tmdb-person" })
            .Concat(new[] { "POST internal/v1/catalog/movies/{id:long}/images", "POST internal/v1/catalog/persons/{id:long}/images" })
            .Concat(new[] { "GET internal/v1/catalog/broadcast-imports/movie", "POST internal/v1/catalog/broadcast-imports" })
            .Concat(new[] { "POST internal/v1/catalog/broadcast-imports/receipt",
                "POST internal/v1/catalog/movies/import-receipts/{index:int:min(0)}" })
            .Order().ToArray();
        var actual = endpoints.SelectMany(endpoint => endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods
            .Select(method => method + " " + endpoint.RoutePattern.RawText)).Order().ToArray();
        Assert.Equal(expected, actual);
        foreach (var endpoint in endpoints)
        {
            Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
            var data = Assert.Single(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
            Assert.Equal(EntraM2MDefaults.CatalogImportPolicy, data.Policy);
            var action = endpoint.Metadata.GetMetadata<ControllerActionDescriptor>()!;
            Assert.True(typeof(InternalCatalogControllerBase).IsAssignableFrom(action.ControllerTypeInfo));
        }
    }

    /// <summary>内部 API 有効時も公開個人データは所有者を分離し、M2M には渡さない。</summary>
    [Fact]
    public async Task PublicPersonalDataRemainsIsolatedFromCatalogCaller()
    {
        using var host = CreateHost();
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        var movie = new Movie { Title = "test" };
        db.Movies.Add(movie);
        await db.SaveChangesAsync(Ct);
        var path = $"/api/v1/users/me/movies/{movie.Id}/wishlist";
        host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "User");
        using var saved = await host.Client.PutAsync(path, null, Ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        using var own = await host.Client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        host.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "OtherUser");
        using var other = await host.Client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        host.Client.DefaultRequestHeaders.Authorization = null;
        using var application = await Send(host.Client, "GET", path, null, Token());
        Assert.True(application.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
        Assert.Single(await db.UserMovieWishlists.ToListAsync(Ct));
    }

    /// <summary>明示的に有効化していない環境には内部ルートを公開しない。</summary>
    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void DefaultConfigurationDoesNotPublishInternalRoutes(string environment)
    {
        using var factory = new AuthorizationApiFactory<CatalogProgram>(environment);
        using var client = factory.CreateClient();
        Assert.DoesNotContain(factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>(),
            endpoint => endpoint.RoutePattern.RawText!.StartsWith("internal/", StringComparison.Ordinal));

    }

    /// <summary>内部 API 有効時も開発用の生存・準備確認へ匿名と正常 M2M の両方でアクセスできる。</summary>
    [Theory]
    [InlineData("/health", false)]
    [InlineData("/health", true)]
    [InlineData("/alive", false)]
    [InlineData("/alive", true)]
    public async Task DevelopmentHealthChecksRemainAccessibleWithInternalCatalog(string path, bool authenticated)
    {
        using var host = CreateHost(environment: "Development");
        using var response = await Send(host.Client, "GET", path, null, authenticated ? Token() : null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(Ct));
        var endpoint = Assert.Single(host.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>().Where(endpoint => endpoint.RoutePattern.RawText == path));
        Assert.NotNull(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
    }

    /// <summary>ヘルスチェックを匿名許可しても既定拒否と内部・公開 API の認証境界を維持する。</summary>
    [Fact]
    public async Task DevelopmentHealthChecksDoNotRelaxApiAuthorization()
    {
        using var host = CreateHost(environment: "Development");
        foreach (var (path, token, status) in new[]
        {
            ("/unlisted", (string?)null, HttpStatusCode.Unauthorized),
            ("/unlisted", Token(), HttpStatusCode.Forbidden),
            (Prefix + "genres/search", (string?)null, HttpStatusCode.Unauthorized),
            (Prefix + "genres/search", Token(), HttpStatusCode.OK),
            ("/api/v1/countries", (string?)null, HttpStatusCode.Unauthorized)
        })
        {
            using var response = await Send(host.Client, "GET", path, null, token);
            Assert.Equal(status, response.StatusCode);
        }
    }

    /// <summary>文書照会が停止しても内部カタログの Entra CCF 認可と公開 API の認証境界を維持する。</summary>
    [Fact]
    public async Task FirebaseModeKeepsEntraM2MOnInternalRoutes()
    {
        var documents = new Mock<IFirebaseHumanDocumentChecker>(MockBehavior.Strict);
        documents.Setup(checker => checker.CheckDocumentsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DocumentAuthorizationStatus.Unavailable);
        using var host = CreateHost(services =>
        {
            services.AddHttpClient("FirebaseSigningKeys").ConfigurePrimaryHttpMessageHandler(() => new FirebaseKeysTransport(keys.First));
            services.AddSingleton(documents.Object);
        }, enforceDocuments: true);
        var token = Token(oid: LegacyIdentityFixture.Owner.DataOwnerId);
        using var internalCatalog = await Send(host.Client, "GET", Prefix + "genres/search", null, token);
        Assert.Equal(HttpStatusCode.OK, internalCatalog.StatusCode);

        var admin = Token(firebase: true);
        using var publicCatalog = await Send(host.Client, "GET", "/api/v1/countries", null, admin);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, publicCatalog.StatusCode);
        using var internalRead = await Send(host.Client, "GET", Prefix + "genres/search", null, admin);
        using var internalWrite = await Send(host.Client, "POST", Prefix + "movies", "{}", admin);
        Assert.Equal(HttpStatusCode.Unauthorized, internalRead.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, internalWrite.StatusCode);

        const string personal = "/api/v1/users/me/movies/1/ownership";
        foreach (var (method, path, body) in new (string, string, string?)[]
        {
            ("GET", personal, null), ("PUT", personal, "{}"), ("DELETE", personal, null),
            ("GET", "/api/v1/users/me/dashboard/stats", null),
            ("GET", "/api/v1/movies/search?ownedOnly=true&sortBy=reviewScore", null),
            ("GET", "/api/v1/movies/1/broadcasts/management", null),
            ("PATCH", "/api/v1/movies/1", "{}"),
            ("POST", "/api/v1/movies/1/images/external", "{}"),
            ("POST", "/api/v1/users/me/movies/ownership/bulk/add", "{}"),
            ("POST", "/api/v1/users/me/movies/ownership/bulk/preview", "{}"),
        })
        {
            using var response = await Send(host.Client, method, path, body, token);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        documents.Verify(checker => checker.CheckDocumentsAsync(admin, It.IsAny<CancellationToken>()), Times.Once);
        documents.VerifyNoOtherCalls();
    }

    private CatalogHost CreateHost(Action<IServiceCollection>? configure = null, string environment = "Testing",
        bool humanImport = false, bool enforceDocuments = false)
    {
        var factory = new CatalogApiFactory(keys.First, configure, environment, humanImport, enforceDocuments);
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<MovieDbContext>().Database.EnsureCreated();
        return new(factory, client);
    }

    private sealed class CatalogApiFactory(RSA key, Action<IServiceCollection>? configure, string environment,
        bool humanImport, bool enforceDocuments) : MovieCollectorApiFactory
    {
        private readonly Dictionary<string, string?> _settings = new()
            {
                ["InternalCatalog:Enabled"] = "true",
                ["Documents:EnforcementEnabled"] = enforceDocuments ? "true" : "false",
                ["EntraM2M:Instance"] = "https://login.microsoftonline.com/", ["EntraM2M:TenantId"] = Tenant,
                ["EntraM2M:ResourceClientId"] = Resource, ["EntraM2M:Audience"] = Resource,
                ["EntraM2M:TokenVersion"] = "2.0", ["EntraM2M:ValidIssuer"] = Issuer, ["EntraM2M:RequiredIdtyp"] = "app",
                ["EntraM2M:PermissionClientAllowlist:Catalog.Import:0"] = Caller,
                ["EntraM2M:ServiceTaskCallerClientIds:0"] = Caller
            };

        protected override string FirebaseProjectId => "catalog-tests";

        private Dictionary<string, string?> Settings
        {
            get
            {
                if (humanImport)
                {
                    _settings["EntraM2M:PermissionClientAllowlist:Catalog.Import:1"] = RegisterCaller;
                    _settings["EntraM2M:HumanTaskCallerClientIds:0"] = RegisterCaller;
                    AddTarget(_settings, "ImportTaskAuthorization", ImportTaskContext.Route, Caller, RegisterResource);
                }
                return _settings;
            }
        }

        /// <summary>entry point が起動時に読む明示 gate を、ホスト構築前に渡す。</summary>
        protected override IHost CreateHost(IHostBuilder builder)
        {
            builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(Settings));
            return base.CreateHost(builder);
        }

        /// <summary>共通の SQLite ホストに OIDC transport と任意の障害 fixture を組み込む。</summary>
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(Settings));
            builder.ConfigureServices(services =>
            {
                services.Configure<JwtBearerOptions>(EntraM2MDefaults.AuthenticationScheme, options =>
                    options.Backchannel = new HttpClient(new MetadataTransport(key)));
                configure?.Invoke(services);
            });
        }
    }

    private string Token(string permission = ApplicationPermissions.CatalogImport, string caller = Caller, bool firebase = false,
        string audience = Resource, Guid? oid = null, string firebaseRole = "Admin")
    {
        var now = DateTimeOffset.UtcNow;
        var payload = new JsonObject
        {
            ["iss"] = firebase ? "https://securetoken.google.com/catalog-tests" : Issuer,
            ["aud"] = firebase ? "catalog-tests" : audience,
            ["tid"] = Tenant, ["ver"] = "2.0", ["idtyp"] = "app", ["azp"] = caller,
            ["roles"] = new JsonArray(permission), ["sub"] = "service-subject",
            ["iat"] = now.ToUnixTimeSeconds(), ["exp"] = now.AddHours(1).ToUnixTimeSeconds()
        };
        if (oid is Guid id) payload["oid"] = id.ToString();
        if (firebase)
        {
            payload["role"] = firebaseRole; payload["app_user_id"] = Resource; payload["claims_version"] = 1;
            payload["auth_time"] = now.ToUnixTimeSeconds();
            payload["firebase"] = new JsonObject { ["sign_in_provider"] = "google.com" };
        }
        var keyId = firebase ? "firebase-catalog-key" : "catalog-key";
        var input = Base64UrlEncoder.Encode(JsonSerializer.Serialize(new { alg = "RS256", kid = keyId }))
            + "." + Base64UrlEncoder.Encode(payload.ToJsonString());
        return input + "." + Base64UrlEncoder.Encode(keys.First.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client, string method, string path, string? body, string? token)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return await client.SendAsync(request, Ct);
    }

    private static void AssertNoPersonalFields(JsonNode node)
    {
        if (node is JsonObject value)
        {
            Assert.DoesNotContain(value.Select(pair => pair.Key.ToLowerInvariant()), key =>
                new[] { "userid", "app_user_id", "isowned", "owned", "ownedonly", "wishlist", "wishlistonly", "reviewscore", "rating", "movies" }.Contains(key));
            foreach (var child in value.Select(pair => pair.Value).OfType<JsonNode>()) AssertNoPersonalFields(child);
        }
        if (node is JsonArray array)
            foreach (var child in array.OfType<JsonNode>()) AssertNoPersonalFields(child);
    }

    private sealed record CatalogHost(WebApplicationFactory<CatalogProgram> Factory, HttpClient Client) : IDisposable
    {
        /// <summary>テストごとの DB と HTTP ホストを解放する。</summary>
        public void Dispose() { Client.Dispose(); Factory.Dispose(); }
    }

    private sealed class FirebaseKeysTransport(RSA key) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(FirebaseHumanAuthenticationTests.KeyResponse(key, "firebase-catalog-key"));
    }

    private sealed class MetadataTransport(RSA key) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri;
            var parameters = key.ExportParameters(false);
            var content = url switch
            {
                Issuer + "/.well-known/openid-configuration" => JsonSerializer.Serialize(new { issuer = Issuer, jwks_uri = "https://login.microsoftonline.com/" + Tenant + "/discovery/keys" }),
                "https://login.microsoftonline.com/" + Tenant + "/discovery/keys" => JsonSerializer.Serialize(new { keys = new[]
                {
                    new { kty = "RSA", use = "sig", alg = "RS256", kid = "catalog-key", n = Base64UrlEncoder.Encode(parameters.Modulus), e = Base64UrlEncoder.Encode(parameters.Exponent) }
                } }),
                _ => throw new InvalidOperationException("想定外の鍵取得先です。")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(content, Encoding.UTF8, "application/json") });
        }
    }
}
