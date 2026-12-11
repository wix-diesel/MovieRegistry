using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace MovieCollector.Tests.Authorization;

/// <summary>Microsoft.Identity.Web と本番 JwtBearer を通して M2M の認証・認可境界を検証する。</summary>
public sealed class EntraM2MAuthenticationTests(FirebaseTestKeys keys) : IClassFixture<FirebaseTestKeys>
{
    private const string Tenant = "4dd986b4-0282-4602-bac9-6f28bdc991ab";
    private const string Resource = "887cbcb6-89ce-4393-b480-3d8438c035c3";
    private const string Client = "a5ee0913-249e-412f-876a-35dad515db2a";
    private const string OtherClient = "519d8446-5f47-497b-ae6a-195115922a32";
    private const string Project = "m2m-boundary-tests";
    private const string Instance = "https://login.microsoftonline.com/";

    /// <summary>固定 tenant、app-only、単一 audience、クレーム型の拒否ケース。</summary>
    public static TheoryData<string, string?> InvalidClaims => new()
    {
        { "iss", "\"https://sts.windows.net/other/\"" },
        { "iss", JsonSerializer.Serialize(Issuer("2.0") + "/") },
        { "aud", "\"wrong-api\"" }, { "aud", JsonSerializer.Serialize(Resource + "/") },
        { "aud", JsonSerializer.Serialize(new[] { Resource }) },
        { "aud", JsonSerializer.Serialize(new[] { Resource, "other" }) },
        { "tid", JsonSerializer.Serialize(OtherClient) }, { "tid", null }, { "tid", "123" },
        { "idtyp", null }, { "idtyp", "\"user\"" }, { "idtyp", "[\"app\"]" },
        { "scp", "\"Catalog.Import\"" }, { "scp", "\"\"" }, { "scp", "null" },
        { "ver", null }, { "ver", "\"1.0\"" }, { "ver", "2.0" },
        { "azp", null }, { "azp", "\"not-a-guid\"" }, { "azp", "[\"ignored\"]" },
        { "roles", null }, { "roles", "[]" }, { "roles", "\"Catalog.Import\"" },
        { "roles", "[123]" }, { "roles", "[\"\"]" }, { "roles", "null" },
        { "urn:movieregistry:unused-m2m-role", "\"Admin\"" },
        { "exp", null }, { "exp", (DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds()).ToString() },
        { "nbf", (DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()).ToString() }
    };

    /// <summary>v1 の appid と v2 の azp を区別し、専用 permission と許可 caller を検証する。</summary>
    [Theory]
    [InlineData("1.0", ApplicationPermissions.CatalogImport, "/catalog")]
    [InlineData("2.0", ApplicationPermissions.CatalogImport, "/catalog")]
    [InlineData("1.0", ApplicationPermissions.UserAuthorizationCheck, "/check")]
    [InlineData("2.0", ApplicationPermissions.UserAuthorizationCheck, "/check")]
    [InlineData("2.0", ApplicationPermissions.ClaimsReconcile, "/reconcile")]
    public async Task ValidApplicationTokenUsesDedicatedIdentity(string version, string permission, string path)
    {
        var settings = Settings(version);
        settings["Firebase:EnablePasswordLogin"] = "true";
        settings["Firebase:PasswordLoginProjectId"] = Project;
        await using var host = await CreateHostAsync(version, settings);
        using var response = await SendAsync(host, Sign(Payload(version, permission)), path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var identity = await response.Content.ReadFromJsonAsync<IdentityDescription>(cancellationToken: TestContext.Current.CancellationToken);
        Assert.NotNull(identity);
        Assert.Equal(EntraM2MDefaults.AuthenticationScheme, identity.Type);
        Assert.Equal(1, identity.Count);
        Assert.False(identity.IsAdmin);
        Assert.False(identity.TokenSaved);
        Assert.Contains(Metadata(version), host.Transport.Urls);
        Assert.Contains(Instance + Tenant + "/discovery/keys", host.Transport.Urls);
    }

    /// <summary>署名が正しくても委任トークン、不正 tenant/audience/型、期限切れは認証しない。</summary>
    [Theory]
    [MemberData(nameof(InvalidClaims))]
    public async Task InvalidApplicationClaimsAreRejected(string name, string? json)
    {
        await using var host = await CreateHostAsync();
        var payload = Payload();
        if (json is null) payload.Remove(name); else payload[name] = JsonNode.Parse(json);
        var token = Sign(payload);
        using var response = await SendAsync(host, token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.Single().ToString());
        Assert.DoesNotContain(token, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.DoesNotContain(host.Logs.Messages, message => message.Contains(token, StringComparison.Ordinal) ||
            message.Contains("service-subject", StringComparison.Ordinal));
    }

    /// <summary>人間用ロール、別 permission、別 caller は Application permission の代用にならない。</summary>
    [Theory]
    [InlineData("Admin", Client)]
    [InlineData("Writer", Client)]
    [InlineData("User", Client)]
    [InlineData(ApplicationPermissions.UserAuthorizationCheck, Client)]
    [InlineData("catalog.import", Client)]
    [InlineData(ApplicationPermissions.CatalogImport, OtherClient)]
    public async Task WrongPermissionOrCallerIsForbidden(string permission, string client)
    {
        await using var host = await CreateHostAsync();
        var payload = Payload(permission: permission);
        payload["azp"] = client;
        using var response = await SendAsync(host, Sign(payload));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>permission ごとの caller 許可は独立し、空や未設定の許可一覧は全許可にならない。</summary>
    [Theory]
    [InlineData("empty")]
    [InlineData("missing")]
    [InlineData("other-permission")]
    public async Task ClosedAllowlistRejectsCaller(string scenario)
    {
        var values = Settings();
        values.Remove("EntraM2M:PermissionClientAllowlist:Catalog.Import:0");
        if (scenario == "empty") values["EntraM2M:PermissionClientAllowlist:Catalog.Import"] = "";
        if (scenario == "other-permission") values["EntraM2M:PermissionClientAllowlist:Catalog.Import:0"] = OtherClient;
        await using var host = await CreateHostAsync(settings: values);
        using var response = await SendAsync(host, Sign(Payload()));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>v1 と v2 の caller フィールドを取り違えて許可しない。</summary>
    [Theory]
    [InlineData("1.0", "appid", "azp")]
    [InlineData("2.0", "azp", "appid")]
    public async Task CallerClaimMustMatchConfiguredVersion(string version, string expected, string wrong)
    {
        await using var host = await CreateHostAsync(version);
        var payload = Payload(version);
        payload.Remove(expected); payload[wrong] = Client;
        using var response = await SendAsync(host, Sign(payload));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>改ざん、別鍵、無署名、アルゴリズム違い、重複キーを拒否する。</summary>
    [Theory]
    [InlineData("wrong-key")]
    [InlineData("tampered")]
    [InlineData("unsigned")]
    [InlineData("hs256")]
    [InlineData("duplicate-client")]
    [InlineData("duplicate-permission")]
    [InlineData("malformed")]
    public async Task InvalidSignaturesAndFormatsAreRejected(string scenario)
    {
        await using var host = await CreateHostAsync();
        var payload = Payload().ToJsonString();
        if (scenario == "duplicate-client") payload = payload[..^1] + ",\"azp\":\"" + OtherClient + "\"}";
        if (scenario == "duplicate-permission") payload = payload[..^1] + ",\"roles\":[\"Admin\"]}";
        var header = scenario switch
        {
            "unsigned" => "{\"alg\":\"none\"}",
            "hs256" => "{\"alg\":\"HS256\",\"kid\":\"entra-key\"}",
            _ => "{\"alg\":\"RS256\",\"kid\":\"entra-key\"}"
        };
        var token = SignJson(header, payload, scenario == "wrong-key" ? keys.Second : keys.First);
        if (scenario == "tampered") token = token.Replace(token.Split('.')[1], Base64UrlEncoder.Encode(payload.Replace(Client, OtherClient)));
        if (scenario == "unsigned") token = token[..(token.LastIndexOf('.') + 1)];
        if (scenario == "malformed") token = "invalid.token.format";
        using var response = await SendAsync(host, token);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>Firebase Admin、人間を模した Entra Admin、無効 Firebase からの他スキーム fallback を拒否する。</summary>
    [Fact]
    public async Task HumanAndApplicationSchemesCannotSubstituteForEachOther()
    {
        await using var host = await CreateHostAsync();
        var human = FirebasePayload();
        human["roles"] = new JsonArray(ApplicationPermissions.CatalogImport);
        human["azp"] = Client; human["idtyp"] = "app";
        using var humanOk = await SendAsync(host, Sign(human, firebase: true), "/human");
        using var humanToM2M = await SendAsync(host, Sign(human, firebase: true));
        Assert.Equal(HttpStatusCode.OK, humanOk.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, humanToM2M.StatusCode);
        var entra = Payload(permission: "Admin");
        entra["role"] = "Admin"; entra["app_user_id"] = Resource; entra["claims_version"] = 1;
        using var entraToHuman = await SendAsync(host, Sign(entra), "/human-admin");
        using var entraToLegacyAdmin = await SendAsync(host, Sign(entra), "/legacy-admin");
        Assert.Equal(HttpStatusCode.Unauthorized, entraToHuman.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, entraToLegacyAdmin.StatusCode);
        using var validEntra = await SendAsync(host, Sign(Payload()));
        using var noFallback = await SendAsync(host, Sign(Payload()), "/human");
        Assert.Equal(HttpStatusCode.OK, validEntra.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, noFallback.StatusCode);
        human["aud"] = "wrong-project";
        using var invalidFirebase = await SendAsync(host, Sign(human, firebase: true), "/human");
        Assert.Equal(HttpStatusCode.Unauthorized, invalidFirebase.StatusCode);
    }

    /// <summary>ポリシー未指定と既定ポリシーは、正常 CCF でも拒否する。</summary>
    [Theory]
    [InlineData("/default")]
    [InlineData("/fallback")]
    public async Task DefaultAndFallbackPoliciesDenyValidTokens(string path)
    {
        await using var host = await CreateHostAsync();
        using var response = await SendAsync(host, Sign(Payload()), path);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var anonymous = await host.Client.GetAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    /// <summary>人間と M2M のポリシーを誤って併記しても、片側の認証成功だけでは許可しない。</summary>
    [Fact]
    public async Task CombinedPoliciesAndMixedIdentitiesAreRejected()
    {
        await using var host = await CreateHostAsync();
        foreach (var token in new[] { Sign(Payload()), Sign(FirebasePayload(), firebase: true) })
        {
            using var response = await SendAsync(host, token, "/combined");
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        }
        var authorization = host.App.Services.GetRequiredService<IAuthorizationService>();
        var service = new ClaimsIdentity([new("roles", ApplicationPermissions.CatalogImport), new("azp", Client)], EntraM2MDefaults.AuthenticationScheme);
        var human = new ClaimsIdentity([new("role", "Admin"), new("app_user_id", Resource), new("claims_version", "1")], FirebaseHumanDefaults.AuthenticationScheme, "sub", "role");
        foreach (var policy in new[] { EntraM2MDefaults.CatalogImportPolicy, FirebaseHumanDefaults.ReaderPolicy })
            Assert.False((await authorization.AuthorizeAsync(new ClaimsPrincipal([service, human]), null, policy)).Succeeded);
    }

    /// <summary>安全な検証オプションと固定 discovery を適用し、旧 Bearer スキームを登録しない。</summary>
    [Fact]
    public async Task RegistrationPinsValidationOptionsWithoutLegacyScheme()
    {
        await using var host = await CreateHostAsync();
        var monitor = host.App.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>();
        var options = monitor.Get(EntraM2MDefaults.AuthenticationScheme);
        Assert.False(options.MapInboundClaims);
        Assert.False(options.IncludeErrorDetails);
        Assert.False(options.SaveToken);
        Assert.Equal(TimeSpan.FromSeconds(30), options.TokenValidationParameters.ClockSkew);
        Assert.Equal(Metadata("2.0"), options.MetadataAddress);
        Assert.Equal([SecurityAlgorithms.RsaSha256], options.TokenValidationParameters.ValidAlgorithms);
        Assert.Null(options.TokenValidationParameters.AudienceValidator);
        Assert.Null(options.TokenValidationParameters.IssuerValidator);
        var schemes = await host.App.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync();
        Assert.DoesNotContain(schemes, scheme => scheme.Name == JwtBearerDefaults.AuthenticationScheme);
    }

    /// <summary>v1 の既存 resource URI を単一 audience として維持できる。</summary>
    [Fact]
    public async Task VersionOneResourceUriAudienceIsSupported()
    {
        var values = Settings("1.0");
        values["EntraM2M:Audience"] = "api://" + Resource;
        await using var host = await CreateHostAsync("1.0", values);
        var payload = Payload("1.0"); payload["aud"] = "api://" + Resource;
        using var response = await SendAsync(host, Sign(payload));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>汎用 JwtBearer 設定から検証先や fallback、許可 audience を緩めない。</summary>
    [Fact]
    public async Task GenericJwtConfigurationCannotRelaxSchemeBoundary()
    {
        var values = Settings();
        values["Authentication:Schemes:EntraM2M:Authority"] = "https://attacker.invalid";
        values["Authentication:Schemes:EntraM2M:MetadataAddress"] = "https://attacker.invalid/metadata";
        values["Authentication:Schemes:EntraM2M:ForwardDefault"] = FirebaseHumanDefaults.AuthenticationScheme;
        values["Authentication:Schemes:EntraM2M:ValidAudiences:0"] = "wrong-api";
        await using var host = await CreateHostAsync(settings: values);
        using var valid = await SendAsync(host, Sign(Payload()));
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        var payload = Payload(); payload["aud"] = "wrong-api";
        using var wrongAudience = await SendAsync(host, Sign(payload));
        using var human = await SendAsync(host, Sign(FirebasePayload(), firebase: true));
        Assert.Equal(HttpStatusCode.Unauthorized, wrongAudience.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, human.StatusCode);
        Assert.All(host.Transport.Urls, url => Assert.False(url.Contains("attacker.invalid", StringComparison.Ordinal)));
    }

    /// <summary>空設定、任意 tenant/issuer、未知 permission、不正 client は登録時に拒否する。</summary>
    [Theory]
    [InlineData("EntraM2M:TenantId", "")]
    [InlineData("EntraM2M:TenantId", "common")]
    [InlineData("EntraM2M:Instance", "https://attacker.invalid/")]
    [InlineData("EntraM2M:ResourceClientId", "")]
    [InlineData("EntraM2M:Audience", "")]
    [InlineData("EntraM2M:Audience", "<UNCONFIRMED>")]
    [InlineData("EntraM2M:ValidIssuer", "https://attacker.invalid")]
    [InlineData("EntraM2M:TokenVersion", "3.0")]
    [InlineData("EntraM2M:RequiredIdtyp", "user")]
    [InlineData("EntraM2M:PermissionClientAllowlist:Admin:0", Client)]
    [InlineData("EntraM2M:PermissionClientAllowlist:Catalog.Import:0", "invalid")]
    public void InvalidConfigurationIsRejected(string key, string value)
    {
        var values = Settings(); values[key] = value;
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddEntraM2MAuthentication(configuration));
    }

    private async Task<TestHost> CreateHostAsync(string version = "2.0", Dictionary<string, string?>? settings = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        var logs = new CapturedLogs();
        builder.Logging.ClearProviders(); builder.Logging.AddProvider(logs);
        builder.Configuration.AddInMemoryCollection(settings ?? Settings(version));
        builder.Services.AddFirebaseHumanAuthentication(builder.Configuration);
        builder.Services.AddEntraM2MAuthentication(builder.Configuration);
        var transport = new MetadataTransport(keys.First, keys.Second, version);
        builder.Services.Configure<JwtBearerOptions>(EntraM2MDefaults.AuthenticationScheme, options => options.Backchannel = new HttpClient(transport));
        builder.Services.AddHttpClient("FirebaseSigningKeys").ConfigurePrimaryHttpMessageHandler(() => transport);
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("HumanAdminTest", new AuthorizationPolicyBuilder()
                .Combine(options.GetPolicy(FirebaseHumanDefaults.ReaderPolicy)!).RequireRole(AppRoles.Admin).Build());
            options.AddPolicy("LegacyAdminTest", new AuthorizationPolicyBuilder(EntraM2MDefaults.AuthenticationScheme).RequireRole(AppRoles.Admin).Build());
        });
        var app = builder.Build(); app.UseAuthentication(); app.UseAuthorization();
        app.MapGet("/catalog", (Func<HttpContext, Task<IResult>>)DescribeAsync).RequireAuthorization(EntraM2MDefaults.CatalogImportPolicy);
        app.MapGet("/check", (Func<HttpContext, Task<IResult>>)DescribeAsync).RequireAuthorization(EntraM2MDefaults.AccessCheckPolicy);
        app.MapGet("/reconcile", (Func<HttpContext, Task<IResult>>)DescribeAsync).RequireAuthorization(EntraM2MDefaults.ClaimsReconcilePolicy);
        app.MapGet("/human", () => Results.Ok()).RequireAuthorization(FirebaseHumanDefaults.ReaderPolicy);
        app.MapGet("/human-admin", () => Results.Ok()).RequireAuthorization("HumanAdminTest");
        app.MapGet("/legacy-admin", () => Results.Ok()).RequireAuthorization("LegacyAdminTest");
        app.MapGet("/combined", () => Results.Ok()).RequireAuthorization(EntraM2MDefaults.CatalogImportPolicy, FirebaseHumanDefaults.SignedInPolicy);
        app.MapGet("/default", () => Results.Ok()).RequireAuthorization();
        app.MapGet("/fallback", () => Results.Ok());
        await app.StartAsync(TestContext.Current.CancellationToken);
        return new(app, app.GetTestClient(), transport, logs);
    }

    private static async Task<IResult> DescribeAsync(HttpContext context)
    {
        var result = await context.AuthenticateAsync(EntraM2MDefaults.AuthenticationScheme);
        return Results.Json(new IdentityDescription(context.User.Identity!.AuthenticationType, context.User.Identities.Count(),
            context.User.IsInRole(AppRoles.Admin), result.Properties?.GetTokenValue("access_token") is not null));
    }

    private static Dictionary<string, string?> Settings(string version = "2.0") => new()
    {
        ["Firebase:ProjectId"] = Project,
        ["EntraM2M:Instance"] = Instance, ["EntraM2M:TenantId"] = Tenant,
        ["EntraM2M:ResourceClientId"] = Resource, ["EntraM2M:Audience"] = Resource,
        ["EntraM2M:TokenVersion"] = version, ["EntraM2M:ValidIssuer"] = Issuer(version), ["EntraM2M:RequiredIdtyp"] = "app",
        ["EntraM2M:PermissionClientAllowlist:Catalog.Import:0"] = Client,
        ["EntraM2M:PermissionClientAllowlist:UserAuthorization.Check:0"] = Client,
        ["EntraM2M:PermissionClientAllowlist:Claims.Reconcile:0"] = Client
    };
    private static string Issuer(string version) => version == "1.0" ? $"https://sts.windows.net/{Tenant}/" : $"{Instance}{Tenant}/v2.0";
    private static string Metadata(string version) => $"{Instance}{Tenant}" + (version == "2.0" ? "/v2.0" : "") + "/.well-known/openid-configuration";
    private static JsonObject Payload(string version = "2.0", string permission = ApplicationPermissions.CatalogImport) => new()
    {
        ["iss"] = Issuer(version), ["aud"] = Resource, ["tid"] = Tenant, ["ver"] = version,
        ["idtyp"] = "app", [version == "1.0" ? "appid" : "azp"] = Client,
        ["roles"] = new JsonArray(permission), ["sub"] = "service-subject", ["oid"] = "service-subject",
        ["iat"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), ["exp"] = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds()
    };
    private static JsonObject FirebasePayload() => new()
    {
        ["iss"] = $"https://securetoken.google.com/{Project}", ["aud"] = Project, ["sub"] = "human-uid",
        ["iat"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), ["auth_time"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        ["exp"] = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds(),
        ["firebase"] = new JsonObject { ["sign_in_provider"] = "google.com" },
        ["role"] = "Admin", ["app_user_id"] = Resource, ["claims_version"] = 1
    };
    private string Sign(JsonObject payload, bool firebase = false) => SignJson(
        JsonSerializer.Serialize(new { alg = "RS256", kid = firebase ? "firebase-key" : "entra-key" }), payload.ToJsonString(), firebase ? keys.Second : keys.First);
    private static string SignJson(string header, string payload, RSA key)
    {
        var input = Base64UrlEncoder.Encode(header) + "." + Base64UrlEncoder.Encode(payload);
        return input + "." + Base64UrlEncoder.Encode(key.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }
    private static async Task<HttpResponseMessage> SendAsync(TestHost host, string token, string path = "/catalog")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await host.Client.SendAsync(request, TestContext.Current.CancellationToken);
    }
    private sealed record IdentityDescription(string? Type, int Count, bool IsAdmin, bool TokenSaved);
    private sealed record TestHost(WebApplication App, HttpClient Client, MetadataTransport Transport, CapturedLogs Logs) : IAsyncDisposable
    {
        /// <summary>ホストとクライアントを解放する。</summary>
        public async ValueTask DisposeAsync() { Client.Dispose(); await App.DisposeAsync(); }
    }
    private sealed class CapturedLogs : ILoggerProvider
    {
        internal ConcurrentBag<string> Messages { get; } = [];
        /// <summary>ログ本文と例外の検査用 logger を返す。</summary>
        public ILogger CreateLogger(string categoryName) => new CaptureLogger(Messages);
        /// <summary>外部リソースは保持しない。</summary>
        public void Dispose() { }
        private sealed class CaptureLogger(ConcurrentBag<string> messages) : ILogger
        {
            /// <summary>スコープ情報は保持しない。</summary>
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            /// <summary>全レベルを検査する。</summary>
            public bool IsEnabled(LogLevel logLevel) => true;
            /// <summary>ログと例外をメモリ内だけに保持する。</summary>
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => messages.Add(formatter(state, exception) + exception);
        }
    }
    private sealed class MetadataTransport(RSA entra, RSA firebase, string version) : HttpMessageHandler
    {
        internal ConcurrentBag<string> Urls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.AbsoluteUri; Urls.Add(url);
            string json;
            if (url == Metadata(version)) json = JsonSerializer.Serialize(new { issuer = Issuer(version), jwks_uri = Instance + Tenant + "/discovery/keys" });
            else if (url == Instance + Tenant + "/discovery/keys")
            {
                var rsa = entra.ExportParameters(false);
                json = JsonSerializer.Serialize(new { keys = new[] { new { kty = "RSA", use = "sig", alg = "RS256", kid = "entra-key", n = Base64UrlEncoder.Encode(rsa.Modulus), e = Base64UrlEncoder.Encode(rsa.Exponent) } } });
            }
            else if (url == "https://www.googleapis.com/robot/v1/metadata/x509/securetoken@system.gserviceaccount.com")
            {
                var certificateRequest = new CertificateRequest("CN=M2M boundary Firebase", firebase, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using var certificate = certificateRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
                json = JsonSerializer.Serialize(new Dictionary<string, string> { ["firebase-key"] = certificate.ExportCertificatePem() });
            }
            else throw new InvalidOperationException("想定外の鍵取得先です。");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
                Headers = { CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromHours(1) } }
            });
        }
    }
}
