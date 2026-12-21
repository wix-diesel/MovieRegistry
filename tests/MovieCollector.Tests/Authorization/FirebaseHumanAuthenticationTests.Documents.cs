using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MovieCollector.Shared.Authorization;
using MovieRegister.Services;
using static MovieCollector.Shared.Authorization.AuthorizationCheckContract;

namespace MovieCollector.Tests.Authorization;

public sealed partial class FirebaseHumanAuthenticationTests
{
    private const string DocumentsPolicy = "FixtureDocuments";
    private const string DocumentServiceToken = "fixture-document-ccf";
    private const string DocumentBaseUrl = "https://authorization.example.test" + Route + "/";

    /// <summary>要求内の再認可で同じ判定を使い、次の要求では同じ本人トークンを再照会する。</summary>
    [Fact]
    public async Task DocumentDecisionIsSharedOnlyWithinOneRequest()
    {
        using var transport = new DocumentTransport();
        await using var host = await CreateDocumentHostAsync(transport);
        var token = transport.UserToken = Sign(Payload(host.Clock));

        using var allowed = await SendAsync(host, token, "/documents");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(1, transport.Requests);

        transport.Body = """{"allowed":false,"reason":"document_action_required"}""";
        using var required = await SendAsync(host, token, "/documents");
        Assert.Equal(HttpStatusCode.Forbidden, required.StatusCode);
        Assert.Equal(DocumentActionRequired, await ReadProblemCodeAsync(required));
        Assert.True(required.Headers.CacheControl?.NoStore);
        Assert.Equal(2, transport.Requests);
        AssertRedacted(host, token);
        Assert.DoesNotContain(host.Logs.Messages, message => message.Contains(DocumentServiceToken, StringComparison.Ordinal));
    }

    /// <summary>通信断、時間切れ、不正な形式、想定外の応答を文書の判定不能として拒否する。</summary>
    [Theory]
    [InlineData("disconnected")]
    [InlineData("timeout")]
    [InlineData("unavailable")]
    [InlineData("oversized")]
    [InlineData("malformed")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("extra")]
    [InlineData("inconsistent")]
    [InlineData("wrong-media-type")]
    [InlineData("bare-m2m-unauthorized")]
    [InlineData("bare-m2m-forbidden")]
    public async Task UnverifiableDocumentDecisionsFailClosed(string failure)
    {
        using var transport = new DocumentTransport { Failure = failure };
        await using var host = await CreateDocumentHostAsync(transport);
        var token = transport.UserToken = Sign(Payload(host.Clock));

        using var response = await SendAsync(host, token, "/documents");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(DocumentsUnavailable, await ReadProblemCodeAsync(response));
        Assert.Equal(TimeSpan.FromSeconds(60), response.Headers.RetryAfter?.Delta);
        Assert.Equal(1, transport.Requests);
        AssertRedacted(host, token);
        Assert.DoesNotContain(host.Logs.Messages, message => message.Contains(DocumentServiceToken, StringComparison.Ordinal));
    }

    /// <summary>UserManager が返した本人の権限不足とトークンの失効を通常の認可応答に反映する。</summary>
    [Theory]
    [InlineData("denied", HttpStatusCode.Forbidden)]
    [InlineData("revoked", HttpStatusCode.Unauthorized)]
    public async Task OrdinaryDocumentCheckDenialsPreserveAuthorizationStatus(string failure, HttpStatusCode expected)
    {
        using var transport = new DocumentTransport { Failure = failure };
        await using var host = await CreateDocumentHostAsync(transport);
        var token = transport.UserToken = Sign(Payload(host.Clock));

        using var response = await SendAsync(host, token, "/documents");
        Assert.Equal(expected, response.StatusCode);
        Assert.Null(response.Content.Headers.ContentType);
        Assert.Equal(1, transport.Requests);
    }

    /// <summary>ロール不足を文書未対応で上書きせず、文書要件のない経路では照会しない。</summary>
    [Fact]
    public async Task DocumentRequirementPreservesOtherPolicyFailuresAndOptIn()
    {
        using var transport = new DocumentTransport { Body = """{"allowed":false,"reason":"document_action_required"}""" };
        await using var host = await CreateDocumentHostAsync(transport);
        var token = transport.UserToken = Sign(Payload(host.Clock));

        using var signedIn = await SendAsync(host, token);
        Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        using var reader = await SendAsync(host, token, "/reader");
        Assert.Equal(HttpStatusCode.OK, reader.StatusCode);
        using var unauthenticated = await host.Client.GetAsync("/documents", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        Assert.Equal(0, transport.Requests);

        using var forbidden = await SendAsync(host, token, "/admin-documents");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Null(forbidden.Content.Headers.ContentType);
    }

    /// <summary>実際の HTTP トランスポートでリダイレクト先へ Firebase トークンを送信しない。</summary>
    [Fact]
    public async Task DocumentCheckDoesNotFollowRedirects()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        var requests = 0;
        var redirected = 0;
        server.MapPost(Route + "/" + CheckDocumentsPath, () =>
        {
            Interlocked.Increment(ref requests);
            return Results.Redirect("/redirected", preserveMethod: true);
        });
        server.MapPost("/redirected", () =>
        {
            Interlocked.Increment(ref redirected);
            return Results.Json(new { allowed = true, reason = Allowed });
        });
        await server.StartAsync(TestContext.Current.CancellationToken);
        await using var host = await CreateDocumentHostAsync(null, server.Urls.Single() + Route + "/");
        var token = Sign(Payload(host.Clock));

        using var response = await SendAsync(host, token, "/documents");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(DocumentsUnavailable, await ReadProblemCodeAsync(response));
        Assert.Equal(1, Volatile.Read(ref requests));
        Assert.Equal(0, Volatile.Read(ref redirected));
    }

    private Task<TestHost> CreateDocumentHostAsync(DocumentTransport? transport, string baseUrl = DocumentBaseUrl) =>
        CreateHostAsync(configure: builder =>
        {
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["M2MClients:UserAuthorization:Instance"] = "https://login.microsoftonline.com/",
                ["M2MClients:UserAuthorization:BaseUrl"] = baseUrl,
                ["M2MClients:UserAuthorization:TenantId"] = "11111111-1111-1111-1111-111111111111",
                ["M2MClients:UserAuthorization:ClientId"] = "22222222-2222-2222-2222-222222222222",
                ["M2MClients:UserAuthorization:ClientSecret"] = "fixture-only",
                ["M2MClients:UserAuthorization:Scope"] = "api://authorization/.default"
            });
            builder.Services.AddUserAuthorizationClient(builder.Configuration, builder.Environment);
            builder.Services.AddKeyedSingleton<IEntraIdTokenProvider, DocumentTokenProvider>("UserAuthorization");
            if (transport is not null)
            {
                builder.Services.AddHttpClient("UserAuthorization", client =>
                {
                    if (transport.Failure == "timeout")
                        client.Timeout = TimeSpan.FromMilliseconds(250);
                }).ConfigurePrimaryHttpMessageHandler(() => transport);
            }
            builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, FirebaseHumanDocumentAuthorizationResultHandler>();
            builder.Services.AddAuthorization(options =>
            {
                var policy = new AuthorizationPolicyBuilder(options.GetPolicy(FirebaseHumanDefaults.ReaderPolicy)!)
                    .AddRequirements(new FirebaseHumanDocumentRequirement());
                options.AddPolicy(DocumentsPolicy, policy.Build());
                options.AddPolicy("FixtureAdminDocuments", policy.RequireRole(AppRoles.Admin).Build());
            });
        }, map: app =>
        {
            app.MapGet("/documents", async (HttpContext http, IAuthorizationService authorization) =>
            {
                var repeated = await authorization.AuthorizeAsync(http.User, http, DocumentsPolicy);
                return repeated.Succeeded ? Results.Ok() : Results.Forbid();
            }).RequireAuthorization(DocumentsPolicy);
            app.MapGet("/admin-documents", () => Results.Ok()).RequireAuthorization("FixtureAdminDocuments");
        });

    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return problem.GetProperty("code").GetString();
    }

    private sealed class DocumentTokenProvider : IEntraIdTokenProvider
    {
        /// <summary>テスト用のサービス資格情報を返す。</summary>
        public Task<string> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult(DocumentServiceToken);
    }

    private sealed class DocumentTransport : HttpMessageHandler
    {
        internal string UserToken { get; set; } = "";
        internal string Body { get; set; } = """{"allowed":true,"reason":"allowed"}""";
        internal string? Failure { get; init; }
        internal int Requests { get; private set; }

        /// <summary>送信先と本文を確認し、指定した内部照会応答を返す。</summary>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(DocumentBaseUrl + CheckDocumentsPath, request.RequestUri?.AbsoluteUri);
            Assert.True(request.Headers.Authorization is { Scheme: "Bearer", Parameter: DocumentServiceToken });
            var posted = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal("userToken", Assert.Single(posted.EnumerateObject()).Name);
            Assert.True(posted.GetProperty("userToken").GetString() == UserToken, "転送された Firebase トークンが一致しません。");

            if (Failure == "disconnected")
                throw new HttpRequestException(UserToken + DocumentServiceToken);
            if (Failure == "timeout")
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);

            return Failure switch
            {
                "unavailable" => Problem(HttpStatusCode.ServiceUnavailable, DocumentsUnavailable),
                "denied" => Problem(HttpStatusCode.Forbidden, Denied),
                "revoked" => Problem(HttpStatusCode.Unauthorized, InvalidUserToken),
                "bare-m2m-unauthorized" => new HttpResponseMessage(HttpStatusCode.Unauthorized),
                "bare-m2m-forbidden" => new HttpResponseMessage(HttpStatusCode.Forbidden),
                "oversized" => Json(new string(' ', MaximumBodyBytes) + Body),
                "malformed" => Json("{"),
                "missing" => Json("""{"reason":"document_action_required"}"""),
                "duplicate" => Json("""{"allowed":false,"allowed":true,"reason":"allowed"}"""),
                "extra" => Json("""{"allowed":true,"reason":"allowed","extra":true}"""),
                "inconsistent" => Json("""{"allowed":true,"reason":"document_action_required"}"""),
                "wrong-media-type" => Json(Body, "text/plain"),
                _ => Json(Body)
            };
        }

        private static HttpResponseMessage Problem(HttpStatusCode status, string code) => new(status)
        {
            Content = JsonContent.Create(new { code }, mediaType: new("application/problem+json"))
        };

        private static HttpResponseMessage Json(string json, string mediaType = "application/json") => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, mediaType)
        };
    }
}
