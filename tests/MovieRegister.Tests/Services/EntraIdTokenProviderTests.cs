using System.Net;
using System.Text.Json;
using Microsoft.Identity.Client;
using MovieRegister.Options;
using MovieRegister.Services;

namespace MovieRegister.Tests.Services;

/// <summary>実 MSAL の CCF リクエストと resource 別 token キャッシュを検証する。</summary>
public sealed class EntraIdTokenProviderTests
{
    /// <summary>同じ caller でも取得先 scope を分け、各 resource の token を MSAL キャッシュから再利用する。</summary>
    [Fact]
    public async Task ClientCredentialsPreservesScopesAndMsalCaches()
    {
        var transport = new TokenTransport();
        using var http = new HttpClient(transport);
        var catalog = CreateProvider("api://catalog/.default", http);
        var users = CreateProvider("api://users/.default", http);
        Assert.Equal("catalog-fixture", await catalog.GetAccessTokenAsync(CancellationToken.None));
        Assert.Equal("users-fixture", await users.GetAccessTokenAsync(CancellationToken.None));
        Assert.Equal("catalog-fixture", await catalog.GetAccessTokenAsync(CancellationToken.None));
        Assert.Equal("users-fixture", await users.GetAccessTokenAsync(CancellationToken.None));
        Assert.Equal(2, transport.Requests.Count);
        Assert.Contains("scope=api%3A%2F%2Fcatalog%2F.default", transport.Requests[0]);
        Assert.Contains("scope=api%3A%2F%2Fusers%2F.default", transport.Requests[1]);
        Assert.All(transport.Requests, value => Assert.Contains("grant_type=client_credentials", value));
    }

    private static EntraIdTokenProvider CreateProvider(string scope, HttpClient http)
    {
        var options = new AzureAdOptions
        {
            TenantId = "11111111-1111-1111-1111-111111111111", ClientId = "22222222-2222-2222-2222-222222222222",
            ClientSecret = "fixture", Scope = scope, Enabled = true
        };
        var app = ConfidentialClientApplicationBuilder.Create(options.ClientId).WithClientSecret(options.ClientSecret)
            .WithAuthority($"https://login.microsoftonline.com/{options.TenantId}", false)
            .WithInstanceDiscovery(false).WithHttpClientFactory(new MsalTransport(http)).Build();
        return new EntraIdTokenProvider(options, app);
    }

    private sealed class MsalTransport(HttpClient http) : IMsalHttpClientFactory
    {
        /// <summary>トークン取得の HTTP transport だけを fixture に置換する。</summary>
        public HttpClient GetHttpClient() => http;
    }

    private sealed class TokenTransport : HttpMessageHandler
    {
        internal List<string> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.EndsWith("/oauth2/v2.0/token", request.RequestUri!.AbsolutePath);
            var form = await request.Content!.ReadAsStringAsync(cancellationToken);
            Requests.Add(form);
            var token = form.Contains("catalog", StringComparison.Ordinal) ? "catalog-fixture" : "users-fixture";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { token_type = "Bearer", access_token = token, expires_in = 3600 }),
                    System.Text.Encoding.UTF8, "application/json")
            };
        }
    }
}
