using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MovieCollector.Shared.Authorization;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures;
using MovieRegistry.Import.API.Infrastructures.Repository;
using static MovieCollector.Shared.Authorization.AuthorizationCheckContract;

namespace MovieRegister.Tests.Integration;

/// <summary>Register の HTTP 認可とタスク所有権を実 JWT Bearer およびリレーショナル DB で検証する。</summary>
public sealed class RegisterAuthorizationHttpTests
{
    private const string Project = "register-fixture";
    private const string Movies = "/api/v1/movies/import/json";
    private const string Tasks = "/api/v1/tasks";
    private const string AdminTasks = "/api/v1/admin/tasks";
    private const long Version = 7;
    private static readonly Guid OwnerId = Guid.NewGuid();
    private static readonly Guid OtherId = Guid.NewGuid();

    /// <summary>既存の JSON とファイルの認可、確認、登録、入力エラーを検証する。</summary>
    [Theory]
    [InlineData("broadcast.csv", AppRoles.Writer, HttpStatusCode.Accepted)]
    [InlineData("broadcast.json", AppRoles.Writer, HttpStatusCode.Accepted)]
    [InlineData("paste.txt", AppRoles.Writer, HttpStatusCode.Accepted)]
    [InlineData("json", AppRoles.Writer, HttpStatusCode.Accepted)]
    [InlineData("broadcast.csv", AppRoles.User, HttpStatusCode.Forbidden)]
    [InlineData("invalid.csv", AppRoles.Writer, HttpStatusCode.BadRequest)]
    [InlineData("large.csv", AppRoles.Writer, HttpStatusCode.RequestEntityTooLarge)]
    public async Task BroadcastImportAcceptsSupportedInputs(string name, string role, HttpStatusCode expected)
    {
        await using var app = new RegisterFactory();
        using var client = await app.OpenAsync(app.Token(OwnerId, role));
        var fileName = name switch
        {
            "paste.txt" or "json" => "broadcast.json",
            "large.csv" => "broadcast.csv",
            _ => name
        };
        var path = Path.Combine(AppContext.BaseDirectory, "TestData", "BroadcastImports", fileName);
        var content = await File.ReadAllBytesAsync(path);
        if (name == "large.csv") Array.Resize(ref content, 1024 * 1024 + 1);

        foreach (var suffix in new[] { "/preview", "" })
        {
            using HttpContent body = name == "json"
                ? new ByteArrayContent(content) { Headers = { ContentType = new MediaTypeHeaderValue("application/json") } }
                : new MultipartFormDataContent { { new ByteArrayContent(content), "file", name } };
            using var response = await client.PostAsync("/api/v1/broadcast-imports" + suffix, body);
            Assert.Equal(expected == HttpStatusCode.Accepted && suffix != "" ? HttpStatusCode.OK : expected, response.StatusCode);
            if (name == "invalid.csv") Assert.Contains("tmdbId", await response.Content.ReadAsStringAsync());
            await using var db = await app.Database.CreateDbContextAsync();
            Assert.Equal(expected == HttpStatusCode.Accepted && suffix == "" ? 1 : 0, await db.ImportTasks.CountAsync());
        }
    }

    /// <summary>ロール階層を適用し、受付で確認した内部 ID とバージョンだけを新規タスクへ保存する。</summary>
    [Theory]
    [InlineData(AppRoles.User, HttpStatusCode.Forbidden)]
    [InlineData(AppRoles.Writer, HttpStatusCode.Accepted)]
    [InlineData(AppRoles.Admin, HttpStatusCode.Accepted)]
    public async Task SubmissionPersistsVerifiedActor(string role, HttpStatusCode status)
    {
        await using var app = new RegisterFactory();
        using var client = await app.OpenAsync(app.Token(OwnerId, role));
        using var response = await SubmitAsync(client);
        Assert.Equal(status, response.StatusCode);

        await using var db = await app.Database.CreateDbContextAsync();
        if (status == HttpStatusCode.Forbidden)
        {
            Assert.Empty(await db.ImportTasks.ToListAsync());
            Assert.Equal(0, app.AuthorizationRequests);
            return;
        }

        var task = await db.ImportTasks.SingleAsync();
        Assert.Equal(ImportTaskActorKind.Human, task.ActorKind);
        Assert.Equal(OwnerId, task.RequestedByAppUserId);
        Assert.Equal(Version, task.RequestedClaimsVersion);
        Assert.Null(task.RequestedByUserId);
        Assert.Null(task.RequestedByClientId);
        Assert.Equal(1, app.AuthorizationRequests);
    }

    /// <summary>再実行は現在の Writer 権限と所有者を要求し、同じ起動予約を重複させない。</summary>
    [Fact]
    public async Task RetryIsOwnerScopedAndThrottled()
    {
        await using var app = new RegisterFactory();
        using var owner = await app.OpenAsync(app.Token(OwnerId, AppRoles.Writer));
        using var other = await app.OpenAsync(app.Token(OtherId, AppRoles.Admin));
        using var reader = await app.OpenAsync(app.Token(OwnerId, AppRoles.User));
        var taskId = await app.SeedAsync(ImportTaskActorKind.Human, appUserId: OwnerId);
        var path = TaskPath(taskId) + "/retry";

        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync(path, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.PostAsync(path, null)).StatusCode);
        using var accepted = await owner.PostAsync(path, null);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        Assert.EndsWith(TaskPath(taskId), accepted.Headers.Location?.AbsolutePath);
        Assert.Equal(HttpStatusCode.Conflict, (await owner.PostAsync(path, null)).StatusCode);
    }

    /// <summary>ジョブの起動結果が不明でも受付 ID と入力を維持する。</summary>
    [Fact]
    public async Task UnconfirmedLaunchPreservesAcceptedTaskAndPayload()
    {
        await using var app = new RegisterFactory(launcher: new UnconfirmedLauncher());
        using var client = await app.OpenAsync(app.Token(OwnerId, AppRoles.Writer));
        using var response = await SubmitAsync(client);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = (await response.Content.ReadFromJsonAsync<AcceptedTask>())!;
        var task = await app.Repository.GetAsync(accepted.TaskId, CancellationToken.None);
        Assert.Equal(ImportTaskStatus.Ready, task!.Status);
        Assert.Equal("Unknown", task.LaunchState);
        await using var db = await app.Database.CreateDbContextAsync();
        Assert.True(await db.ImportPayloads.AnyAsync(payload => payload.TaskId == accepted.TaskId));
    }

    private sealed class UnconfirmedLauncher : IImportJobLauncher
    {
        public Task<DotNext.Result<bool>> LaunchAsync(Guid taskId, CancellationToken ct) =>
            Task.FromResult(DotNext.Result.FromException<bool>(new ImportJobLaunchException(outcomeUnknown: true)));
    }

    /// <summary>別人のタスクは Writer と Admin の通常 API の双方で表示・取消できない。</summary>
    [Theory]
    [InlineData(AppRoles.Writer)]
    [InlineData(AppRoles.Admin)]
    public async Task TaskAccessIsScopedToAuthenticatedOwner(string role)
    {
        await using var app = new RegisterFactory();
        using var client = await app.OpenAsync(app.Token(OwnerId, role));
        var own = await app.SeedAsync(ImportTaskActorKind.Human, appUserId: OwnerId);
        var other = await app.SeedAsync(ImportTaskActorKind.Human, appUserId: OtherId);
        var svc = await app.SeedAsync(ImportTaskActorKind.Service, clientId: OwnerId);

        Assert.Equal([own], await IdsAsync(client, Tasks));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(TaskPath(own))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(TaskPath(other))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(TaskPath(other))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(TaskPath(svc))).StatusCode);
        Assert.Equal(ImportTaskStatus.Ready, (await app.Repository.GetAsync(other, CancellationToken.None))!.Status);
    }

    /// <summary>本人の同時取消は一つだけ成功し、キャンセル済み履歴を保持する。</summary>
    [Fact]
    public async Task SimultaneousCancellationSucceedsOnce()
    {
        await using var app = new RegisterFactory();
        using var client = await app.OpenAsync(app.Token(OwnerId, AppRoles.Writer));
        using var accepted = await SubmitAsync(client);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var id = (await accepted.Content.ReadFromJsonAsync<AcceptedTask>())!.TaskId;

        var responses = await Task.WhenAll(client.DeleteAsync(TaskPath(id)), client.DeleteAsync(TaskPath(id)));
        Assert.Equal(new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict },
            responses.Select(x => x.StatusCode).Order().ToArray());
        var stored = await app.Repository.GetAsync(id, CancellationToken.None);
        Assert.Equal(ImportTaskStatus.Canceled, stored!.Status);
        Assert.Equal(string.Empty, stored.PayloadFilePath);
        Assert.Equal(OwnerId, stored.RequestedByAppUserId);
        Assert.Equal(Version, stored.RequestedClaimsVersion);
    }

    /// <summary>旧 GUID を直接照合せず、明示補完済みの OID と管理者専用の旧履歴を区別する。</summary>
    [Fact]
    public async Task UnknownLegacyTasksAreOnlyAccessibleThroughAdminRoutes()
    {
        await using var app = new RegisterFactory();
        using var writer = await app.OpenAsync(app.Token(OwnerId, AppRoles.Writer));
        using var admin = await app.OpenAsync(app.Token(OtherId, AppRoles.Admin));
        var legacyOid = Guid.NewGuid();
        var known = await app.SeedAsync(ImportTaskActorKind.Human, appUserId: OwnerId, legacyOid: legacyOid);
        var unknown = await app.SeedAsync(ImportTaskActorKind.Unknown, legacyOid: OwnerId);
        var missingOid = await app.SeedAsync(ImportTaskActorKind.Unknown);

        Assert.Equal([known], await IdsAsync(writer, Tasks));
        Assert.Empty(await IdsAsync(admin, Tasks));
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(TaskPath(unknown))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await writer.DeleteAsync(TaskPath(unknown))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await writer.GetAsync(AdminTasks)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await writer.DeleteAsync(TaskPath(unknown, AdminTasks))).StatusCode);
        Assert.Equal(new[] { unknown, missingOid }.Order(), (await IdsAsync(admin, AdminTasks)).Order());
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync(TaskPath(unknown, AdminTasks))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.DeleteAsync(TaskPath(known, AdminTasks))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(TaskPath(unknown, AdminTasks))).StatusCode);

        var stored = await app.Repository.GetAsync(known, CancellationToken.None);
        Assert.Equal(legacyOid, stored!.RequestedByUserId);
        Assert.Null(stored.RequestedClaimsVersion);
    }

    /// <summary>署名付き Entra 委任トークンと CCF トークンを公開 API で拒否する。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntraTokenDoesNotReachHumanEndpoints(bool appOnly)
    {
        await using var app = new RegisterFactory(environment: "Production");
        using var client = await app.OpenAsync(app.Token(OwnerId, AppRoles.Admin,
            issuer: "https://login.microsoftonline.com/fixture/v2.0", appOnly: appOnly));
        Assert.Equal(HttpStatusCode.Unauthorized, (await SubmitAsync(client)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Tasks)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(AdminTasks)).StatusCode);
        Assert.Equal(0, app.AuthorizationRequests);
        await using var db = await app.Database.CreateDbContextAsync();
        Assert.Empty(await db.ImportTasks.ToListAsync());
    }

    /// <summary>最新照会の拒否、失効、障害、バージョン不一致を区別し、タスクを作らない。</summary>
    [Theory]
    [InlineData("denied", HttpStatusCode.Forbidden)]
    [InlineData("revoked", HttpStatusCode.Unauthorized)]
    [InlineData("unavailable", HttpStatusCode.ServiceUnavailable)]
    [InlineData("different_version", HttpStatusCode.Forbidden)]
    public async Task CurrentAuthorizationFailsClosed(string decision, HttpStatusCode status)
    {
        await using var app = new RegisterFactory(decision: decision);
        using var client = await app.OpenAsync(app.Token(OwnerId, AppRoles.Writer));
        using var submission = await SubmitAsync(client);
        using var list = await client.GetAsync(Tasks);
        Assert.Equal(status, submission.StatusCode);
        Assert.Equal(status, list.StatusCode);
        if (status == HttpStatusCode.ServiceUnavailable)
        {
            var problem = await submission.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(Unavailable, problem.GetProperty("code").GetString());
        }

        await using var db = await app.Database.CreateDbContextAsync();
        Assert.Empty(await db.ImportTasks.ToListAsync());
    }

    /// <summary>文書未対応や判定不能時は Writer と管理者の直接操作を拒否し、タスクの作成や取消を行わない。</summary>
    [Theory]
    [InlineData(AppRoles.Writer, DocumentActionRequired, HttpStatusCode.Forbidden)]
    [InlineData(AppRoles.Admin, DocumentActionRequired, HttpStatusCode.Forbidden)]
    [InlineData(AppRoles.Writer, DocumentsUnavailable, HttpStatusCode.ServiceUnavailable)]
    [InlineData(AppRoles.Admin, DocumentsUnavailable, HttpStatusCode.ServiceUnavailable)]
    public async Task DocumentsBlockDirectSubmissionAndTaskOperations(string role, string code, HttpStatusCode status)
    {
        await using var app = new RegisterFactory(decision: code);
        using var client = await app.OpenAsync(app.Token(OwnerId, role));
        var own = await app.SeedAsync(ImportTaskActorKind.Human, appUserId: OwnerId);

        using var movie = await SubmitAsync(client);
        await AssertDocumentProblemAsync(movie, status, code);

        const string broadcasts = "/api/v1/broadcast-imports";
        var broadcast = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "TestData",
            "BroadcastImports", "broadcast.json"));
        foreach (var path in new[] { broadcasts, broadcasts + "/preview" })
        {
            using var content = new ByteArrayContent(broadcast) { Headers = { ContentType = new("application/json") } };
            using var response = await client.PostAsync(path, content);
            await AssertDocumentProblemAsync(response, status, code);
        }

        await AssertTaskOperationsBlockedAsync(Tasks, own);
        var expectedChecks = 6;
        if (role == AppRoles.Admin)
        {
            var legacy = await app.SeedAsync(ImportTaskActorKind.Unknown);
            await AssertTaskOperationsBlockedAsync(AdminTasks, legacy);
            expectedChecks += 3;
        }

        await using var db = await app.Database.CreateDbContextAsync();
        var tasks = await db.ImportTasks.ToListAsync();
        Assert.Equal(role == AppRoles.Admin ? 2 : 1, tasks.Count);
        Assert.All(tasks, task => Assert.Equal(ImportTaskStatus.Ready, task.Status));
        Assert.Equal(expectedChecks, app.AuthorizationRequests);

        async Task AssertTaskOperationsBlockedAsync(string prefix, Guid id)
        {
            using var list = await client.GetAsync(prefix);
            await AssertDocumentProblemAsync(list, status, code);
            using var detail = await client.GetAsync(TaskPath(id, prefix));
            await AssertDocumentProblemAsync(detail, status, code);
            using var delete = await client.DeleteAsync(TaskPath(id, prefix));
            await AssertDocumentProblemAsync(delete, status, code);
        }
    }

    private static async Task AssertDocumentProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(status == HttpStatusCode.ServiceUnavailable ? TimeSpan.FromSeconds(60) : (TimeSpan?)null,
            response.Headers.RetryAfter?.Delta);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, problem.GetProperty("code").GetString());
    }

    private static string TaskPath(Guid id, string prefix = Tasks) => $"{prefix}/{id}";

    private static Task<HttpResponseMessage> SubmitAsync(HttpClient client) =>
        client.PostAsJsonAsync(Movies, new[] { new { title = "テスト映画" } });

    private static async Task<Guid[]> IdsAsync(HttpClient client, string path) =>
        (await client.GetFromJsonAsync<AcceptedTask[]>(path))!.Select(x => x.TaskId).ToArray();

    private sealed record AcceptedTask(Guid TaskId);

    private sealed class RegisterFactory(string decision = "allowed", string environment = "Testing", IImportJobLauncher? launcher = null)
        : WebApplicationFactory<Program>
    {
        private const string KeyId = "firebase-fixture-key";
        private readonly RSA _key = RSA.Create(2048);
        private readonly string _root = Path.Combine(Path.GetTempPath(), $"register-auth-{Guid.NewGuid():N}");
        private int _authorizationRequests;
        internal int AuthorizationRequests => _authorizationRequests;

        internal IImportTaskRepository Repository => Services.GetRequiredService<IImportTaskRepository>();
        internal IDbContextFactory<ImportTaskDbContext> Database =>
            Services.GetRequiredService<IDbContextFactory<ImportTaskDbContext>>();

        private Dictionary<string, string?> Settings => new()
        {
            ["Firebase:ProjectId"] = Project,
            ["MovieRegisterApi:UseInternalCatalog"] = "true",
            ["ImportJob:ExecutionMode"] = "Local",
            ["EntraM2M:Instance"] = "https://login.microsoftonline.com/",
            ["EntraM2M:TenantId"] = "11111111-1111-1111-1111-111111111111",
            ["EntraM2M:ResourceClientId"] = "33333333-3333-3333-3333-333333333333",
            ["EntraM2M:Audience"] = "33333333-3333-3333-3333-333333333333",
            ["EntraM2M:TokenVersion"] = "2.0",
            ["EntraM2M:ValidIssuer"] = "https://login.microsoftonline.com/11111111-1111-1111-1111-111111111111/v2.0",
            ["EntraM2M:RequiredIdtyp"] = "app",
            ["EntraM2M:PermissionClientAllowlist:ImportTask.Verify:0"] = "44444444-4444-4444-4444-444444444444",
            ["M2MClients:Catalog:BaseUrl"] = "https://collector.example.test/internal/v1/catalog/",
            ["M2MClients:Catalog:TenantId"] = "11111111-1111-1111-1111-111111111111",
            ["M2MClients:Catalog:ClientId"] = "22222222-2222-2222-2222-222222222222",
            ["M2MClients:Catalog:ClientSecret"] = "fixture",
            ["M2MClients:Catalog:Scope"] = "api://catalog/.default",
            ["ConnectionStrings:ImportTasks"] = "Server=unused;Database=fixture;Trusted_Connection=True",
            ["Migrations:RunOnStartup"] = "false",
            ["M2MClients:UserAuthorization:BaseUrl"] = "https://usermanager.example.test/internal/v1/authorization/",
            ["M2MClients:UserAuthorization:Instance"] = "https://login.microsoftonline.com/",
            ["M2MClients:UserAuthorization:TenantId"] = "11111111-1111-1111-1111-111111111111",
            ["M2MClients:UserAuthorization:ClientId"] = "22222222-2222-2222-2222-222222222222",
            ["M2MClients:UserAuthorization:ClientSecret"] = "fixture",
            ["M2MClients:UserAuthorization:Scope"] = "api://33333333-3333-3333-3333-333333333333/.default",
        };

        /// <inheritdoc />
        protected override IHost CreateHost(IHostBuilder builder)
        {
            builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(Settings));
            return base.CreateHost(builder);
        }

        /// <inheritdoc />
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(Settings));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IHostedService>();
                if (launcher is not null)
                    services.AddSingleton(launcher);
                services.RemoveAll<ImportTaskDbContext>();
                services.RemoveAll<DbContextOptions<ImportTaskDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<ImportTaskDbContext>>();
                services.RemoveAll<IDbContextFactory<ImportTaskDbContext>>();
                services.AddDbContextFactory<ImportTaskDbContext>(options =>
                    options.UseSqlite($"Data Source={Path.Combine(_root, "tasks.db")};Pooling=False"));
                services.Configure<PayloadStorageOptions>(options => options.BasePath = Path.Combine(_root, "payloads"));

                services.AddHttpClient("Catalog")
                    .ConfigurePrimaryHttpMessageHandler(() => new StubTransport(_ => new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new { movieId = 1, title = "映画" })
                    }))
                    .ConfigureAdditionalHttpMessageHandlers((handlers, _) => handlers.Clear());
                services.AddHttpClient("FirebaseSigningKeys")
                    .ConfigurePrimaryHttpMessageHandler(() => new StubTransport(_ => KeyResponse()));
                services.AddHttpClient("UserAuthorization")
                    .ConfigurePrimaryHttpMessageHandler(() => new StubTransport(AuthorizationResponse))
                    .ConfigureAdditionalHttpMessageHandlers((handlers, _) => handlers.Clear());
            });
        }

        internal async Task<HttpClient> OpenAsync(string? token = null)
        {
            Directory.CreateDirectory(_root);
            var client = CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
            await using var db = await Database.CreateDbContextAsync();
            await db.Database.EnsureCreatedAsync();
            if (token is not null) client.DefaultRequestHeaders.Authorization = new("Bearer", token);
            return client;
        }

        internal string Token(Guid userId, string role, string? issuer = null, bool appOnly = false)
        {
            var now = DateTimeOffset.UtcNow;
            var claims = new Dictionary<string, object>
            {
                ["sub"] = "fixture-uid",
                ["app_user_id"] = userId.ToString(),
                ["claims_version"] = Version,
                ["auth_time"] = now.AddMinutes(-2).ToUnixTimeSeconds(),
                ["role"] = role,
                ["firebase"] = JsonSerializer.SerializeToElement(new { sign_in_provider = "google.com" }),
            };
            if (appOnly)
            {
                claims["idtyp"] = "app";
                claims["oid"] = userId.ToString();
                claims["roles"] = new[] { role };
            }

            return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Claims = claims,
                Issuer = issuer ?? $"https://securetoken.google.com/{Project}",
                Audience = Project,
                IssuedAt = now.AddMinutes(-1).UtcDateTime,
                Expires = now.AddMinutes(15).UtcDateTime,
                SigningCredentials = new SigningCredentials(new RsaSecurityKey(_key) { KeyId = KeyId },
                    SecurityAlgorithms.RsaSha256)
            });
        }

        internal async Task<Guid> SeedAsync(ImportTaskActorKind kind, Guid? appUserId = null, Guid? legacyOid = null,
            Guid? clientId = null)
        {
            var task = await Repository.CreateAsync(new ImportTask
            {
                TaskId = Guid.NewGuid(),
                ActorKind = kind,
                RequestedByAppUserId = appUserId,
                RequestedByUserId = legacyOid,
                RequestedByClientId = clientId,
                Status = ImportTaskStatus.Ready,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow
            }, "{}"u8.ToArray(), CancellationToken.None);
            return task.TaskId;
        }

        private HttpResponseMessage KeyResponse()
        {
            var request = new CertificateRequest("CN=Register integration test", _key,
                HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new Dictionary<string, string> { [KeyId] = certificate.ExportCertificatePem() }),
                Headers = { CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromHours(1) } }
            };
        }

        private HttpResponseMessage AuthorizationResponse(HttpRequestMessage request)
        {
            Interlocked.Increment(ref _authorizationRequests);
            Assert.Equal(AuthorizationCheckContract.Route + "/check", request.RequestUri!.AbsolutePath);
            using var body = JsonDocument.Parse(request.Content!.ReadAsStream());
            Assert.Equal(AuthorizationCheckContract.ImportSubmit, body.RootElement.GetProperty("action").GetString());
            return decision switch
            {
                "unavailable" => new(HttpStatusCode.ServiceUnavailable),
                DocumentsUnavailable => new(HttpStatusCode.ServiceUnavailable)
                {
                    Content = JsonContent.Create(new { code = DocumentsUnavailable },
                        mediaType: new MediaTypeHeaderValue("application/problem+json"))
                },
                "revoked" => new(HttpStatusCode.Unauthorized)
                {
                    Content = JsonContent.Create(new { code = AuthorizationCheckContract.InvalidUserToken },
                        mediaType: new MediaTypeHeaderValue("application/problem+json"))
                },
                "denied" => JsonDecision(new(false, AuthorizationCheckContract.Denied, null, Guid.NewGuid())),
                DocumentActionRequired => JsonDecision(new(false, DocumentActionRequired, null, Guid.NewGuid())),
                _ => JsonDecision(new(true, AuthorizationCheckContract.Allowed,
                    decision == "different_version" ? Version + 1 : Version, Guid.NewGuid()))
            };
        }

        private static HttpResponseMessage JsonDecision(AuthorizationCheckDecision value) =>
            new(HttpStatusCode.OK) { Content = JsonContent.Create(value) };

        /// <inheritdoc />
        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            _key.Dispose();
            if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class StubTransport(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(send(request));
    }
}
