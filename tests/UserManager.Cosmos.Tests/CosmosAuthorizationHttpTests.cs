using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Encodings.Web;
using DotNext;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Moq;
using MovieCollector.Shared.Authorization;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Interfaces;
using UserManager.API.Application.Services;
using UserManager.API.Controllers;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructure.Authorization;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.Cosmos.Tests;

/// <summary>公開の最新認可と Catalog の内部フレンド照会を Cosmos DB 付きで実行する。</summary>
public sealed class CosmosAuthorizationHttpTests(CosmosEmulatorFixture fixture) : IClassFixture<CosmosEmulatorFixture>
{
    private const string Project = "cosmos-http-fixture";
    private const string Issuer = "https://securetoken.google.com/" + Project;
    private const string CatalogId = "55555555-5555-5555-5555-555555555555";
    private const string DifferentCaller = "11111111-1111-1111-1111-111111111111";
    private const string KeyId = "fixture-signing-key";
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>別サービスの呼び出しを拒否し、相互フレンドの停止直後と DB 障害時に所有者を返さない。</summary>
    [Fact]
    public async Task InternalFriendsAndPublicAuthorizationFailClosed()
    {
        var (id, store) = await fixture.CreateStoreAsync(Ct);
        var viewer = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var db = new CosmosUserDataSession(store, TimeProvider.System);
        AddUser(db, viewer, "viewer");
        AddUser(db, owner, "owner");
        db.Add(new FriendRegistration { UserId = viewer, FriendId = owner });
        db.Add(new FriendRegistration { UserId = owner, FriendId = viewer });
        await db.SaveChangesAsync(Ct);

        using var rsa = RSA.Create(2048);
        var signingRequest = new CertificateRequest("CN=Cosmos HTTP test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var now = DateTimeOffset.UtcNow;
        using var certificate = signingRequest.CreateSelfSigned(now.AddDays(-1), now.AddDays(1));
        var bearer = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = Project, IssuedAt = now.UtcDateTime, Expires = now.AddHours(1).UtcDateTime,
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(rsa) { KeyId = KeyId }, SecurityAlgorithms.RsaSha256),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = "viewer", ["auth_time"] = now.ToUnixTimeSeconds(), ["app_user_id"] = viewer.ToString("D"),
                ["role"] = AppRoles.User, ["claims_version"] = 2,
                ["firebase"] = new Dictionary<string, object> { ["sign_in_provider"] = "google.com" }
            }
        });

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Configuration["Firebase:ProjectId"] = Project;
        builder.Configuration["Friends:Enabled"] = "true";
        builder.Configuration["Friends:CatalogClientId"] = CatalogId;
        builder.Services.AddControllers().AddApplicationPart(typeof(InternalAuthorizationController).Assembly);
        builder.Services.AddFirebaseCurrentAuthorization(builder.Configuration);
        builder.Services.AddHttpClient("FirebaseSigningKeys")
            .ConfigurePrimaryHttpMessageHandler(() => new KeyTransport(certificate.ExportCertificatePem()));
        builder.Services.AddAuthentication().AddScheme<AuthenticationSchemeOptions, CatalogAuthentication>("CatalogFixture", _ => { });
        builder.Services.AddAuthorizationBuilder().AddPolicy(EntraM2MDefaults.AccessCheckPolicy,
            policy => policy.AddAuthenticationSchemes("CatalogFixture").RequireAuthenticatedUser());
        builder.Services.AddSingleton(store);
        UserManager.API.Program.AddCosmosDatabase(builder.Services, builder.Configuration, builder.Environment);
        UserManager.API.Program.AddFriendServices(builder.Services);
        builder.Services.AddScoped<UserManagementUnitOfWork>();
        builder.Services.AddScoped<DocumentStatusService>();
        builder.Services.AddScoped<InternalAuthorizationService>();
        var firebase = new Mock<IFirebaseUserAdmin>(MockBehavior.Strict);
        firebase.Setup(admin => admin.VerifyIdTokenAsync(bearer, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.FromValue(new FirebaseVerifiedIdentity { Uid = "viewer", AuthenticatedAt = now }));
        builder.Services.AddSingleton(firebase.Object);
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.MapControllers();
        app.MapGet("/current", () => Results.Ok()).RequireAuthorization(FirebaseHumanDefaults.CurrentPolicy);
        await app.StartAsync(Ct);
        using var client = app.GetTestClient();

        using var allowed = await SendFriendsAsync(CatalogId);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(owner, Assert.Single((await allowed.Content.ReadFromJsonAsync<FriendIdentity[]>(Ct))!).UserId);
        using var wrongCaller = await SendFriendsAsync(DifferentCaller);
        Assert.Equal(HttpStatusCode.Forbidden, wrongCaller.StatusCode);
        using var authorized = await SendCurrentAsync();
        Assert.Equal(HttpStatusCode.OK, authorized.StatusCode);

        var edited = await db.UserAsync(owner, Ct);
        edited!.Status = UserStatuses.Suspended;
        await db.SaveChangesAsync(Ct);
        using var none = await SendFriendsAsync(CatalogId);
        Assert.Empty((await none.Content.ReadFromJsonAsync<FriendIdentity[]>(Ct))!);

        var stoppedViewer = await db.UserAsync(viewer, Ct);
        stoppedViewer!.Status = UserStatuses.Suspended;
        await db.SaveChangesAsync(Ct);
        using var denied = await SendCurrentAsync();
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        await fixture.DeleteStoreAsync(id, Ct);
        using var inaccessible = await SendFriendsAsync(CatalogId);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, inaccessible.StatusCode);
        using var publicUnavailable = await SendCurrentAsync();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, publicUnavailable.StatusCode);

        async Task<HttpResponseMessage> SendFriendsAsync(string caller)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/v1/authorization/friends")
            {
                Content = JsonContent.Create(new AuthorizationCheckRequest { UserToken = bearer, Action = "friends.read" })
            };
            request.Headers.Add("X-Catalog-Fixture", caller);
            return await client.SendAsync(request, Ct);
        }

        async Task<HttpResponseMessage> SendCurrentAsync()
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/current");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            return await client.SendAsync(request, Ct);
        }
    }

    private static void AddUser(UserDataSession db, Guid id, string uid)
    {
        db.Add(new User { UserId = id, UserName = uid, Email = uid + "@example.test" });
        db.Add(new UserIdentity { UserId = id, Issuer = Issuer, ExternalUserId = uid });
        db.Add(new ClaimsSyncState
        {
            UserId = id, DesiredVersion = 2, SyncedVersion = 2, Status = ClaimsSyncStatuses.Synced,
            PendingActions = ClaimsSyncActions.None
        });
    }

    private sealed class KeyTransport(string certificate) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new Dictionary<string, string> { [KeyId] = certificate }),
                Headers = { CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromMinutes(5) } }
            });
    }

    private sealed class CatalogAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var caller = Request.Headers["X-Catalog-Fixture"].ToString();
            if (caller.Length == 0)
                return Task.FromResult(AuthenticateResult.NoResult());
            var principal = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Name, caller)], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
