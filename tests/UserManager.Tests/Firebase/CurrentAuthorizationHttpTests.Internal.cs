using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using MovieCollector.Shared.Authorization;
using MovieRegister.MovieRegisterApi;
using MovieRegister.Services;
using UserManager.API.Controllers;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructure.Authorization;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;
using static MovieCollector.Shared.Authorization.AuthorizationCheckContract;

namespace UserManager.Tests.Firebase;

public sealed partial class CurrentAuthorizationHttpTests
{
    private const string Tenant = "aaaaaaaa-0000-0000-0000-000000000001";
    private const string Resource = "aaaaaaaa-0000-0000-0000-000000000002";
    private const string Collector = "aaaaaaaa-0000-0000-0000-000000000003";
    private const string Register = "aaaaaaaa-0000-0000-0000-000000000004";
    private const string Cli = "aaaaaaaa-0000-0000-0000-000000000005";
    private const string EntraIssuer = "https://login.microsoftonline.com/" + Tenant + "/v2.0";
    private static readonly RsaSecurityKey EntraKey = new(System.Security.Cryptography.RSA.Create(2048)) { KeyId = "authorization-tests" };

    /// <summary>署名済み CCF と Firebase を照合し、降格後は同じ入力で拒否する。</summary>
    [Theory]
    [InlineData(AppRoles.Writer)]
    [InlineData(AppRoles.Admin)]
    public async Task InternalClientUsesUserManagerTokenAndDoesNotCachePermission(string initialRole)
    {
        await using var host = await TestHost.StartAsync(initialRole, internalAuthorization: true);
        using var caller = CreateCaller(host.CreateHandler, ServiceToken(Collector));
        var client = caller.GetRequiredService<UserAuthorizationClient>();
        var firebase = host.Token(initialRole);

        var allow = await client.CheckAsync(firebase, CatalogWrite, Ct);
        Assert.Equal(AuthorizationCheckStatus.Allowed, allow.Status);
        Assert.Equal(2, allow.Decision!.CurrentVersion);
        Assert.NotEqual(Guid.Empty, allow.Decision.DecisionId);
        Assert.Equal(1, caller.GetRequiredKeyedService<FixedTokenProvider>("UserAuthorization").Requests);
        Assert.Equal(0, caller.GetRequiredKeyedService<FixedTokenProvider>("Catalog").Requests);

        await host.ChangeAsync((_, user, _, state) =>
        {
            user.Role = AppRoles.User;
            state.DesiredVersion++;
            state.SyncedVersion = state.DesiredVersion;
        });
        var deny = await client.CheckAsync(firebase, CatalogWrite, Ct);
        Assert.Equal(AuthorizationCheckStatus.Forbidden, deny.Status);
        Assert.Equal(Denied, deny.Decision!.Reason);
        Assert.Null(deny.Decision.CurrentVersion);
        Assert.NotEqual(allow.Decision.DecisionId, deny.Decision.DecisionId);
        Assert.Equal(2, caller.GetRequiredKeyedService<FixedTokenProvider>("UserAuthorization").Requests);

        var stale = await client.CheckAsync(host.Firebase.Token(appUserId: host.UserId, role: AppRoles.User, version: 2), PersonalBulk, Ct);
        Assert.Equal(AuthorizationCheckStatus.Forbidden, stale.Status);
        var personal = await client.CheckAsync(host.Firebase.Token(appUserId: host.UserId, role: AppRoles.User, version: 3), PersonalBulk, Ct);
        Assert.Equal(AuthorizationCheckStatus.Allowed, personal.Status);
    }

    /// <summary>M2M の audience・caller・permission は本文や人間の認証状態と独立に検査する。</summary>
    [Theory]
    [InlineData("audience", HttpStatusCode.Unauthorized)]
    [InlineData("firebase", HttpStatusCode.Unauthorized)]
    [InlineData("client", HttpStatusCode.Forbidden)]
    [InlineData("permission", HttpStatusCode.Forbidden)]
    public async Task InternalCheckRejectsInvalidServiceIdentity(string scenario, HttpStatusCode status)
    {
        await using var host = await TestHost.StartAsync(internalAuthorization: true);
        var firebase = host.Token(AppRoles.Admin);
        var service = scenario switch
        {
            "audience" => ServiceToken(Collector, audience: "other-audience"),
            "firebase" => firebase,
            "client" => ServiceToken(Cli),
            _ => ServiceToken(Collector, permission: AppRoles.Admin)
        };
        using var result = await SendAsync(host, "check", service, new { userToken = firebase, action = CatalogWrite });
        Assert.Equal(status, result.StatusCode);
        Assert.Empty(host.Firebase.Requests);
    }

    /// <summary>署名が無効か、トークン失効の場合は呼出し側が 401 相当として扱う。</summary>
    [Theory]
    [InlineData("wrong-signature")]
    [InlineData("wrong-project")]
    [InlineData("revoked")]
    public async Task InternalCheckDistinguishesInvalidUserToken(string scenario)
    {
        await using var host = await TestHost.StartAsync(internalAuthorization: true, documentEnforcement: true);
        using var caller = CreateCaller(host.CreateHandler, ServiceToken(Collector));
        var token = host.Firebase.Token(scenario, host.UserId, AppRoles.Admin, 2);
        if (scenario == "revoked")
            host.Firebase.ValidSince = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        var result = await caller.GetRequiredService<UserAuthorizationClient>().CheckAsync(token, CatalogWrite, Ct);
        Assert.Equal(AuthorizationCheckStatus.InvalidUserToken, result.Status);
    }

    /// <summary>DB または Firebase 側で検証不能になった場合は拒否判定と区別する。</summary>
    [Theory]
    [InlineData("database")]
    [InlineData("firebase")]
    [InlineData("keys")]
    public async Task InternalCheckDistinguishesDependencyFailure(string dependency)
    {
        await using var host = await TestHost.StartAsync(databaseUnavailable: dependency == "database",
            internalAuthorization: true, documentEnforcement: true);
        if (dependency == "firebase")
            host.Firebase.ErrorStatus = 503;
        host.Firebase.SigningKeysUnavailable = dependency == "keys";
        var service = ServiceToken(Collector);
        var user = host.Token(AppRoles.Admin);
        using var caller = CreateCaller(host.CreateHandler, service);
        var result = await caller.GetRequiredService<UserAuthorizationClient>().CheckAsync(user, CatalogWrite, Ct);
        Assert.Equal(AuthorizationCheckStatus.Unavailable, result.Status);
        Assert.Null(result.Decision);

        using var response = await SendAsync(host, "check", service, new { userToken = user, action = CatalogWrite });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(60), response.Headers.RetryAfter?.Delta);
        Assert.Contains(Unavailable, await response.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>文書状況より先に操作に必要なロールと本人の停止状態を確認する。</summary>
    [Theory]
    [InlineData(AppRoles.User, CatalogWrite, false)]
    [InlineData(AppRoles.User, ImportSubmit, false)]
    [InlineData(AppRoles.User, PersonalBulk, true)]
    public async Task InternalCheckRejectsIneligibleUsersBeforeCheckingDocuments(string role, string action, bool suspended)
    {
        await using var host = await TestHost.StartAsync(role, internalAuthorization: true, documentEnforcement: true);
        if (suspended)
            await host.ChangeAsync((_, user, _, _) => user.Status = UserStatuses.Suspended);

        using var caller = CreateCaller(host.CreateHandler, ServiceToken(Collector));
        var result = await caller.GetRequiredService<UserAuthorizationClient>().CheckAsync(host.Token(role), action, Ct);
        Assert.Equal(AuthorizationCheckStatus.Forbidden, result.Status);
        Assert.Equal(Denied, result.Decision?.Reason);
        Assert.Null(result.Decision?.CurrentVersion);
    }

    /// <summary>対話中の照会の actor 偽装、タスクの他 caller、古い版や別 actor を拒否する。</summary>
    [Fact]
    public async Task InternalTaskCheckOnlyAcceptsRegisterAndCurrentPersistedContext()
    {
        await using var host = await TestHost.StartAsync(AppRoles.Writer, internalAuthorization: true);
        var register = ServiceToken(Register);
        var saved = new TaskAuthorizationCheckRequest(Guid.NewGuid(), host.UserId, 2, ImportExecute);
        using var collectorResponse = await SendAsync(host, "check-task", ServiceToken(Collector), saved);
        Assert.Equal(HttpStatusCode.Forbidden, collectorResponse.StatusCode);
        using var cliResponse = await SendAsync(host, "check-task", ServiceToken(Cli), saved);
        Assert.Equal(HttpStatusCode.Forbidden, cliResponse.StatusCode);
        using var impersonation = await SendAsync(host, "check", register,
            new { userToken = host.Token(AppRoles.Writer), action = ImportSubmit, actorId = host.UserId });
        Assert.Equal(HttpStatusCode.BadRequest, impersonation.StatusCode);
        using var signedImpersonation = await SendAsync(host, "check", register, new
        {
            userToken = host.Firebase.Token(appUserId: Guid.NewGuid(), role: AppRoles.Writer, version: 2),
            action = ImportSubmit
        });
        Assert.Equal(HttpStatusCode.OK, signedImpersonation.StatusCode);
        Assert.False((await signedImpersonation.Content.ReadFromJsonAsync<AuthorizationCheckDecision>(Ct))!.Allowed);

        using var wrongAction = await SendAsync(host, "check-task", register, saved with { Action = CatalogWrite });
        Assert.Equal(HttpStatusCode.BadRequest, wrongAction.StatusCode);
        using var anonymous = await SendAsync(host, "check-task", host.Token(AppRoles.Writer), saved);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var caller = CreateCaller(host.CreateHandler, register);
        var client = caller.GetRequiredService<UserAuthorizationClient>();
        Assert.Equal(AuthorizationCheckStatus.Allowed,
            (await client.CheckTaskAsync(saved.TaskId, saved.ActorId, saved.Version, Ct)).Status);
        Assert.Equal(AuthorizationCheckStatus.Forbidden,
            (await client.CheckTaskAsync(saved.TaskId, Guid.NewGuid(), saved.Version, Ct)).Status);

        host.Firebase.ErrorStatus = 503;
        Assert.Equal(AuthorizationCheckStatus.Unavailable,
            (await client.CheckTaskAsync(saved.TaskId, saved.ActorId, saved.Version, Ct)).Status);
        host.Firebase.ErrorStatus = null;
        host.Firebase.Disabled = true;
        Assert.Equal(AuthorizationCheckStatus.Forbidden,
            (await client.CheckTaskAsync(saved.TaskId, saved.ActorId, saved.Version, Ct)).Status);
        host.Firebase.Disabled = false;
        await host.ChangeAsync((_, _, _, state) => { state.DesiredVersion++; state.SyncedVersion++; });
        Assert.Equal(AuthorizationCheckStatus.Forbidden,
            (await client.CheckTaskAsync(saved.TaskId, saved.ActorId, saved.Version, Ct)).Status);
    }

    /// <summary>許可した保存済みタスクでも、受付後の降格や停止を最新の DB で拒否する。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InternalTaskCheckDeniesDemotedOrSuspendedActor(bool suspend)
    {
        await using var host = await TestHost.StartAsync(AppRoles.Writer, internalAuthorization: true);
        using var caller = CreateCaller(host.CreateHandler, ServiceToken(Register));
        var client = caller.GetRequiredService<UserAuthorizationClient>();
        var taskId = Guid.NewGuid();
        Assert.Equal(AuthorizationCheckStatus.Allowed, (await client.CheckTaskAsync(taskId, host.UserId, 2, Ct)).Status);

        await host.ChangeAsync((_, user, _, _) =>
        {
            if (suspend) user.Status = UserStatuses.Suspended;
            else user.Role = AppRoles.User;
        });

        Assert.Equal(AuthorizationCheckStatus.Forbidden, (await client.CheckTaskAsync(taskId, host.UserId, 2, Ct)).Status);
    }

    /// <summary>保存済みタスクの照合が SQL Server 上の最新バージョンと停止を毎回参照する。</summary>
    [SqlServerFact]
    public async Task InternalTaskCheckReadsCurrentSqlServerState()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var sql = database.Open();
        await using var host = await TestHost.StartAsync(AppRoles.Writer, connection: sql.Database.GetConnectionString(),
            internalAuthorization: true);
        using var caller = CreateCaller(host.CreateHandler, ServiceToken(Register));
        var client = caller.GetRequiredService<UserAuthorizationClient>();
        var taskId = Guid.NewGuid();

        Assert.Equal(AuthorizationCheckStatus.Allowed, (await client.CheckTaskAsync(taskId, host.UserId, 2, Ct)).Status);
        await host.ChangeAsync((_, user, _, _) => user.Status = UserStatuses.Suspended);
        Assert.Equal(AuthorizationCheckStatus.Forbidden, (await client.CheckTaskAsync(taskId, host.UserId, 2, Ct)).Status);
    }

    /// <summary>長さのない本文も 16 KiB を超えた時点で拒否し、入力値を応答に出さない。</summary>
    [Fact]
    public async Task InternalCheckEnforcesSizeAndSanitizesInputErrors()
    {
        await using var host = await TestHost.StartAsync(internalAuthorization: true);
        var firebase = host.Token(AppRoles.Admin);
        var json = JsonSerializer.Serialize(new { userToken = firebase, action = CatalogWrite });
        var service = ServiceToken(Collector);
        using var atLimit = new UnknownLengthJson(json.PadRight(MaximumBodyBytes));
        using var accepted = await SendContentAsync(host, "check", service, atLimit);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.True(accepted.Headers.CacheControl?.NoStore);
        using var aboveLimit = new UnknownLengthJson(json.PadRight(MaximumBodyBytes + 1));
        using var rejected = await SendContentAsync(host, "check", service, aboveLimit);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, rejected.StatusCode);

        using var malformed = new UnknownLengthJson(json[..^1] + ",\"action\":\"personal.bulk\"}");
        using var bad = await SendContentAsync(host, "check", service, malformed);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.False((await bad.Content.ReadAsStringAsync(Ct)).Contains(firebase, StringComparison.Ordinal));
    }

    /// <summary>HTTP 障害、時間切れ、矛盾した結果は許可として扱わず、自動再試行もしない。</summary>
    [Theory]
    [InlineData("unreachable")]
    [InlineData("timeout")]
    [InlineData("malformed")]
    [InlineData("inconsistent")]
    [InlineData("redirect")]
    public async Task InternalClientFailsClosedOnTransportOrContractFailure(string scenario)
    {
        var transport = new FailureTransport(scenario);
        using var caller = CreateCaller(() => transport, ServiceToken(Collector), shortTimeout: true);
        var result = await caller.GetRequiredService<UserAuthorizationClient>().CheckAsync("synthetic", CatalogWrite, Ct);
        Assert.Equal(AuthorizationCheckStatus.Unavailable, result.Status);
        Assert.Equal(1, transport.Requests);
    }

    /// <summary>既定状態では内部ルートが存在せず、本番では明示構成で専用スキームを登録する。</summary>
    [Fact]
    public async Task InternalRoutesRequireExplicitEnablement()
    {
        await using var host = await TestHost.StartAsync(internalAuthorization: false);
        using var response = await SendAsync(host, "check", ServiceToken(Collector), new { userToken = "test", action = CatalogWrite });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var documents = await SendAsync(host, CheckDocumentsPath, ServiceToken(Collector), new { userToken = "test" });
        Assert.Equal(HttpStatusCode.NotFound, documents.StatusCode);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        ConfigureInternalAuthorization(builder, enabled: true);
        Assert.Contains(builder.Services, service => service.ServiceType == typeof(UserManager.API.Application.Services.InternalAuthorizationService));
    }

    private static void ConfigureInternalAuthorization(WebApplicationBuilder builder, bool enabled)
    {
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FirebaseAdmin:Enabled"] = "true",
            ["InternalAuthorization:Enabled"] = enabled.ToString(),
            ["EntraM2M:Instance"] = "https://login.microsoftonline.com/",
            ["EntraM2M:TenantId"] = Tenant, ["EntraM2M:ResourceClientId"] = Resource,
            ["EntraM2M:Audience"] = Resource, ["EntraM2M:TokenVersion"] = "2.0",
            ["EntraM2M:ValidIssuer"] = EntraIssuer, ["EntraM2M:RequiredIdtyp"] = "app",
            ["EntraM2M:PermissionClientAllowlist:UserAuthorization.Check:0"] = Collector,
            ["EntraM2M:PermissionClientAllowlist:UserAuthorization.Check:1"] = Register,
            ["EntraM2M:TaskCallerClientIds:0"] = Register
        });
        builder.Services.AddControllers().AddApplicationPart(typeof(InternalAuthorizationController).Assembly)
            .UseAdminUsersMode(true).AddInternalAuthorization(builder.Configuration);
        builder.Services.Configure<JwtBearerOptions>(EntraM2MDefaults.AuthenticationScheme, options =>
        {
            var metadata = new OpenIdConnectConfiguration { Issuer = EntraIssuer };
            metadata.SigningKeys.Add(EntraKey);
            options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata);
        });
    }

    private static string ServiceToken(string caller, string audience = Resource, string permission = ApplicationPermissions.UserAuthorizationCheck)
        => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = EntraIssuer, Audience = audience, SigningCredentials = new SigningCredentials(EntraKey, SecurityAlgorithms.RsaSha256),
            Claims = new Dictionary<string, object>
            {
                ["tid"] = Tenant, ["ver"] = "2.0", ["idtyp"] = "app", ["azp"] = caller, ["roles"] = new[] { permission }
            }
        });

    private static async Task<HttpResponseMessage> SendAsync<T>(TestHost host, string path, string token, T body)
    {
        using var json = JsonContent.Create(body);
        return await SendContentAsync(host, path, token, json);
    }

    private static async Task<HttpResponseMessage> SendContentAsync(TestHost host, string path, string token, HttpContent content)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Route + "/" + path) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await host.Http.SendAsync(request, Ct);
    }

    private static ServiceProvider CreateCaller(Func<HttpMessageHandler> transport, string userManagerToken, bool shortTimeout = false)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Testing" });
        builder.AddServiceDefaults();
        foreach (var target in new[] { "Catalog", "UserAuthorization" })
        {
            var prefix = $"M2MClients:{target}:";
            var catalog = target == "Catalog";
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                [prefix + "BaseUrl"] = catalog ? "https://catalog.test/internal/v1/catalog/" : $"https://localhost{Route}/",
                [prefix + "TenantId"] = Tenant, [prefix + "ClientId"] = Collector,
                [prefix + "ClientSecret"] = "synthetic-fixture", [prefix + "Scope"] = $"api://{target}/.default"
            });
        }
        var services = builder.Services;
        services.AddEntraM2MHttpClient("Catalog", builder.Configuration, builder.Environment);
        services.AddUserAuthorizationClient(builder.Configuration, builder.Environment);
        var catalogToken = new FixedTokenProvider(ServiceToken(Collector, audience: "catalog"));
        var authorizationToken = new FixedTokenProvider(userManagerToken);
        services.AddKeyedSingleton("Catalog", catalogToken);
        services.AddKeyedSingleton<IEntraIdTokenProvider>("Catalog", catalogToken);
        services.AddKeyedSingleton("UserAuthorization", authorizationToken);
        services.AddKeyedSingleton<IEntraIdTokenProvider>("UserAuthorization", authorizationToken);
        services.AddHttpClient("UserAuthorization", client =>
        {
            if (shortTimeout)
                client.Timeout = TimeSpan.FromMilliseconds(100);
        }).ConfigurePrimaryHttpMessageHandler(transport);
        return services.BuildServiceProvider();
    }

    private sealed class FixedTokenProvider(string accessToken) : IEntraIdTokenProvider
    {
        internal int Requests { get; private set; }

        /// <summary>対象別のトークン取得を記録する。</summary>
        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(accessToken);
        }
    }

    private sealed class UnknownLengthJson : HttpContent
    {
        private readonly byte[] _body;

        internal UnknownLengthJson(string value)
        {
            _body = Encoding.UTF8.GetBytes(value);
            Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }

        protected override bool TryComputeLength(out long length) { length = 0; return false; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(_body, Ct).AsTask();
    }

    private sealed class FailureTransport(string scenario) : HttpMessageHandler
    {
        internal int Requests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            if (scenario == "unreachable") throw new HttpRequestException();
            if (scenario == "timeout") await Task.Delay(Timeout.Infinite, cancellationToken);
            if (scenario == "redirect")
                return new(HttpStatusCode.TemporaryRedirect) { Headers = { Location = new Uri("https://other.test/") } };

            var json = scenario == "malformed" ? "{\"allowed\":true}" :
                JsonSerializer.Serialize(new { allowed = true, reason = Denied, currentVersion = 2, decisionId = Guid.NewGuid() });
            return new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }
}
