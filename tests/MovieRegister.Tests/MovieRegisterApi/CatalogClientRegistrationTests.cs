using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using MovieRegister.MovieRegisterApi;
using MovieRegister.Options;
using MovieRegister.Services;

namespace MovieRegister.Tests.MovieRegisterApi;

/// <summary>送信 CCF 設定の分離と起動時の拒否を確認する。</summary>
public sealed class CatalogClientRegistrationTests
{
    private const string Tenant = "11111111-1111-1111-1111-111111111111";
    private const string Caller = "22222222-2222-2222-2222-222222222222";

    /// <summary>既定の実 HTTP transport がリダイレクト先へ token を転送しない。</summary>
    [Fact]
    public async Task AuthenticatedClientDoesNotFollowRedirects()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        var redirected = false;
        var authorized = false;
        server.MapGet("/internal/v1/catalog/genres/search", (HttpContext context) =>
        {
            authorized = context.Request.Headers.Authorization == "Bearer fixture";
            return Results.Redirect("/capture");
        });
        server.MapGet("/capture", () => { redirected = true; return Results.Json(Array.Empty<object>()); });
        await server.StartAsync();
        try
        {
            var address = server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            var settings = Settings();
            settings["M2MClients:Catalog:BaseUrl"] = address + "/internal/v1/catalog/";
            var services = new ServiceCollection();
            services.AddMovieRegisterCatalogClient(Config(settings), Environment("Testing"));
            var tokens = new Mock<IEntraIdTokenProvider>();
            tokens.Setup(value => value.GetAccessTokenAsync(It.IsAny<CancellationToken>())).ReturnsAsync("fixture");
            services.AddKeyedSingleton<IEntraIdTokenProvider>("Catalog", tokens.Object);
            using var provider = services.BuildServiceProvider();
            var error = await Assert.ThrowsAsync<HttpRequestException>(() => provider.GetRequiredService<IMovieRegisterApiClient>().GetGenresAsync(CancellationToken.None));
            Assert.Equal(HttpStatusCode.Found, error.StatusCode);
            Assert.True(authorized);
            Assert.False(redirected);
        }
        finally
        {
            await server.StopAsync();
        }
    }

    /// <summary>資格情報・scope・接続先の欠落を内部クライアント登録時に拒否する。</summary>
    [Theory]
    [InlineData("TenantId", "")]
    [InlineData("ClientId", "")]
    [InlineData("ClientSecret", "")]
    [InlineData("Scope", "")]
    [InlineData("Scope", "api://catalog/access_as_user")]
    [InlineData("Scope", "api://catalog/.default api://users/.default")]
    [InlineData("Scope", "api://catalog/.default?value=invalid")]
    [InlineData("BaseUrl", "")]
    [InlineData("BaseUrl", "https://collector.example.invalid/api/v1/")]
    [InlineData("BaseUrl", "http://collector.example.invalid/internal/v1/catalog/")]
    [InlineData("BaseUrl", "https://user:password@collector.example.invalid/internal/v1/catalog/")]
    [InlineData("Instance", "http://login.microsoftonline.com/")]
    [InlineData("Enabled", "false")]
    public void InternalClientRejectsInvalidConfiguration(string field, string value)
    {
        var settings = Settings();
        settings[$"M2MClients:Catalog:{field}"] = value;
        Assert.ThrowsAny<Exception>(() => new ServiceCollection().AddMovieRegisterCatalogClient(Config(settings), Environment("Testing")));
    }

    /// <summary>指定した Docker ホストの内部 API は開発・検証環境に限り HTTP を許可する。</summary>
    [Theory]
    [InlineData("Development", "Catalog", "http://host.docker.internal:8080/internal/v1/catalog/")]
    [InlineData("Testing", "UserAuthorization", "http://host.docker.internal:8086/internal/v1/authorization/")]
    [InlineData("Development", "Catalog", "http://collector:8080/internal/v1/catalog/")]
    [InlineData("Development", "Catalog", "http://collector:9180/internal/v1/catalog/")]
    [InlineData("Development", "UserAuthorization", "http://usermanager:8080/internal/v1/authorization/")]
    [InlineData("Development", "UserAuthorization", "http://host.docker.internal:8186/internal/v1/authorization/")]
    [InlineData("Testing", "ImportTaskAuthorization", "http://register:8080/internal/v1/import-authorization/")]
    public void LocalDockerInternalClientAcceptsExpectedEndpoints(string environment, string target, string address)
    {
        var settings = Settings();
        foreach (var field in new[] { "TenantId", "ClientId", "ClientSecret", "Scope" })
            settings[$"M2MClients:{target}:{field}"] = settings[$"M2MClients:Catalog:{field}"];
        settings[$"M2MClients:{target}:BaseUrl"] = address;
        settings[$"M2MClients:{target}:AllowLocalDockerHttp"] = "true";
        new ServiceCollection().AddEntraM2MHttpClient(target, Config(settings), Environment(environment));
    }

    /// <summary>開発環境以外や異なるホスト・経路への HTTP 送信を拒否する。</summary>
    [Theory]
    [InlineData("Production", "http://host.docker.internal:8080/internal/v1/catalog/")]
    [InlineData("Production", "http://collector:8080/internal/v1/catalog/")]
    [InlineData("Development", "http://usermanager:8080/internal/v1/catalog/")]
    [InlineData("Staging", "http://host.docker.internal:8080/internal/v1/catalog/")]
    [InlineData("Development", "http://host.docker.internal:8080/internal/v1/catalog/other")]
    [InlineData("Development", "http://host.docker.internal.example:8080/internal/v1/catalog/")]
    [InlineData("Development", "http://host.docker.internal:8080/internal/v1/catalog/?query=1")]
    public void LocalDockerInternalClientRejectsOtherHttpDestinations(string environment, string address)
    {
        var settings = Settings();
        settings["M2MClients:Catalog:BaseUrl"] = address;
        settings["M2MClients:Catalog:AllowLocalDockerHttp"] = "true";
        Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddEntraM2MHttpClient("Catalog", Config(settings), Environment(environment)));
    }

    /// <summary>Docker 接続先への HTTP は明示的な許可がなければ拒否する。</summary>
    [Fact]
    public void LocalDockerInternalClientRequiresExplicitHttpPermission()
    {
        var settings = Settings();
        settings["M2MClients:Catalog:BaseUrl"] = "http://collector:9180/internal/v1/catalog/";
        Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AddEntraM2MHttpClient("Catalog", Config(settings), Environment("Development")));
    }

    /// <summary>送信先ごとに異なる singleton token provider と HTTP client を保持する。</summary>
    [Fact]
    public void DifferentAudiencesHaveSeparateProvidersAndClients()
    {
        var settings = Settings();
        foreach (var field in new[] { "TenantId", "ClientId", "ClientSecret", "Instance" })
            settings[$"M2MClients:UserAuthorization:{field}"] = settings[$"M2MClients:Catalog:{field}"];
        settings["M2MClients:UserAuthorization:BaseUrl"] = "https://users.example.invalid/internal/v1/authorization/";
        settings["M2MClients:UserAuthorization:Scope"] = "api://users/.default";
        var services = new ServiceCollection();
        services.AddMovieRegisterCatalogClient(Config(settings), Environment("Testing"));
        services.AddEntraM2MHttpClient("UserAuthorization", Config(settings), Environment("Production"));
        using var provider = services.BuildServiceProvider();
        var catalog = provider.GetRequiredKeyedService<IEntraIdTokenProvider>("Catalog");
        Assert.Same(catalog, provider.GetRequiredKeyedService<IEntraIdTokenProvider>("Catalog"));
        Assert.NotSame(catalog, provider.GetRequiredKeyedService<IEntraIdTokenProvider>("UserAuthorization"));
        var clients = provider.GetRequiredService<IHttpClientFactory>();
        using var catalogClient = clients.CreateClient("Catalog");
        using var userClient = clients.CreateClient("UserAuthorization");
        Assert.Equal("collector.example.invalid", catalogClient.BaseAddress!.Host);
        Assert.Equal("users.example.invalid", userClient.BaseAddress!.Host);
    }

    /// <summary>token を付与する前に別ホスト・内部経路外へのリクエストを拒否する。</summary>
    [Theory]
    [InlineData("https://other.example.invalid/internal/v1/catalog/genres")]
    [InlineData("https://collector.example.invalid/api/v1/genres")]
    [InlineData("https://collector.example.invalid/internal/v1/catalog-evil/genres")]
    [InlineData("http://collector.example.invalid/internal/v1/catalog/genres")]
    public async Task HandlerRejectsOtherDestinations(string destination)
    {
        var provider = new Mock<IEntraIdTokenProvider>(MockBehavior.Strict);
        using var client = new HttpClient(new EntraIdAuthorizationHandler(provider.Object, Microsoft.Extensions.Options.Options.Create(new AzureAdOptions { Enabled = true }),
            new Uri("https://collector.example.invalid/internal/v1/catalog/")) { InnerHandler = new RecordingTransport() });
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync(destination));
        provider.VerifyNoOtherCalls();
    }

    /// <summary>空 token や取得障害で匿名の HTTP リクエストを送らない。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TokenFailureDoesNotSendRequest(bool throws)
    {
        var provider = new Mock<IEntraIdTokenProvider>();
        var setup = provider.Setup(value => value.GetAccessTokenAsync(It.IsAny<CancellationToken>()));
        if (throws) setup.ThrowsAsync(new InvalidOperationException("fixture failure"));
        else setup.ReturnsAsync("");
        var transport = new RecordingTransport();
        using var client = new HttpClient(new EntraIdAuthorizationHandler(provider.Object, Microsoft.Extensions.Options.Options.Create(new AzureAdOptions { Enabled = true })) { InnerHandler = transport });
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("https://collector.example.invalid/"));
        Assert.Null(transport.Uri);
    }

    private static Dictionary<string, string?> Settings() => new()
    {
        ["MovieRegisterApi:UseInternalCatalog"] = "true",
        ["M2MClients:Catalog:BaseUrl"] = "https://collector.example.invalid/internal/v1/catalog/",
        ["M2MClients:Catalog:Instance"] = "https://login.microsoftonline.com/",
        ["M2MClients:Catalog:TenantId"] = Tenant, ["M2MClients:Catalog:ClientId"] = Caller,
        ["M2MClients:Catalog:ClientSecret"] = "fixture", ["M2MClients:Catalog:Scope"] = "api://catalog/.default"
    };

    private static IConfiguration Config(Dictionary<string, string?> values) => new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    private static IHostEnvironment Environment(string name)
    {
        var environment = new Mock<IHostEnvironment>();
        environment.SetupGet(value => value.EnvironmentName).Returns(name);
        return environment.Object;
    }

    private sealed class RecordingTransport : HttpMessageHandler
    {
        internal Uri? Uri { get; private set; }
        internal string? Authorization { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri = request.RequestUri;
            Authorization = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("[]", System.Text.Encoding.UTF8, "application/json") });
        }
    }
}
