using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using DotNext;
using Moq;
using UserDto = UserManager.API.Application.DTOs.UserDto;
using UserManager.API.Application.Interfaces;
using CatalogProgram = MovieRegistry.Catalog.API.Program;

namespace MovieCollector.Tests.Authorization;

/// <summary>三つのAPIで実際に公開される操作と認可境界を固定する。</summary>
public sealed class EndpointAuthorizationTests
{
    /// <summary>環境ごとの全ルート・実効ポリシーと認証スキームを検査する。</summary>
    [Theory]
    [InlineData("Testing")]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task AllApisMatchAuthorizationManifest(string environment)
    {
        await VerifyAsync<CatalogProgram>("Collector", environment);
        await VerifyAsync<MovieRegistry.Import.API.Program>("Register", environment);
        await VerifyAsync<UserManager.API.Program>("UserManager", environment);
    }

    /// <summary>未登録操作・ポリシー削除・匿名化が検査の失敗になる。</summary>
    [Theory]
    [InlineData("追加")]
    [InlineData("Reader付き追加")]
    [InlineData("ポリシー削除")]
    [InlineData("匿名化")]
    public void DetectsAuthorizationBoundaryChanges(string mutation)
    {
        var expected = ReadManifest("Collector");
        using var factory = new AuthorizationApiFactory<CatalogProgram>("Testing");
        using var client = factory.CreateClient();
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>()
            .Endpoints.Cast<RouteEndpoint>().ToList();
        AssertMatches(expected, endpoints.SelectMany(Describe));
        if (mutation.EndsWith("追加", StringComparison.Ordinal))
        {
            var metadata = new List<object> { new HttpMethodMetadata(["GET"]) };
            if (mutation == "Reader付き追加") metadata.Add(new AuthorizeAttribute("Reader"));
            var endpoint = new RouteEndpoint(_ => Task.CompletedTask,
                RoutePatternFactory.Parse("/api/v1/unlisted"), 0,
                new EndpointMetadataCollection(metadata), "未指定操作");
            endpoints.Add(endpoint);
        }
        else
        {
            var original = endpoints[0];
            var metadata = original.Metadata.Where(item => mutation != "ポリシー削除" || item is not IAuthorizeData).ToList();
            if (mutation == "匿名化") metadata.Add(new AllowAnonymousAttribute());
            endpoints[0] = new RouteEndpoint(original.RequestDelegate!, original.RoutePattern,
                original.Order, new EndpointMetadataCollection(metadata), original.DisplayName);
        }
        Assert.NotEmpty(Differences(expected, endpoints.SelectMany(Describe)));
    }

    /// <summary>文書要件の有効時も、公開サムネイルは匿名で取得できる。</summary>
    [Fact]
    public async Task PublicThumbnailAllowsAnonymousRequestsToReachAction()
    {
        var id = Guid.Parse("10000000-0000-0000-0000-000000000001");
        var service = new Mock<IUserService>(MockBehavior.Strict);
        service.Setup(x => x.GetByIdAsync(id)).ReturnsAsync(new Result<UserDto?>(new UserDto
        {
            UserId = id,
            ThumbnailUrl = $"/api/v1/users/{id}/thumbnail",
        }));
        var image = new byte[] { 0xff, 0xd8, 0xff, 0xd9 };
        var storage = new Mock<IThumbnailStorageService>(MockBehavior.Strict);
        storage.Setup(x => x.DownloadAsync($"thumbnails/{id}", It.IsAny<CancellationToken>()))
            .ReturnsAsync(((Stream)new MemoryStream(image), "image/jpeg"));
        using var factory = new AuthorizationApiFactory<UserManager.API.Program>("Production");
        using var configured = factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Documents:EnforcementEnabled"] = "true" }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IUserService>();
                services.AddSingleton(service.Object);
                services.RemoveAll<IThumbnailStorageService>();
                services.AddSingleton(storage.Object);
            });
        });
        using var client = configured.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        using var response = await client.GetAsync($"/api/v1/users/{id}/thumbnail", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(image, await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));
    }

    private static async Task VerifyAsync<TProgram>(string api, string environment) where TProgram : class
    {
        using var factory = new AuthorizationApiFactory<TProgram>(environment);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false,
        });
        // 旧人間登録に相当する署名付き委任トークンを用意する。実アカウント・鍵は使わない。
        using var key = RSA.Create(2048);
        var legacyToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = "https://login.microsoftonline.com/11111111-1111-1111-1111-111111111111/v2.0",
            Audience = "22222222-2222-2222-2222-222222222222",
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(key), SecurityAlgorithms.RsaSha256),
            Claims = new Dictionary<string, object>
            {
                ["oid"] = "33333333-3333-3333-3333-333333333333",
                ["scp"] = "access_as_user",
                ["roles"] = new[] { "Admin" }
            }
        });
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>()
            .Endpoints.Cast<RouteEndpoint>().ToArray();
        var expected = ReadManifest(api).ToList();
        if (environment == "Development")
        {
            expected.Add(new("*", "/health", "-", "yes"));
            if (api != "UserManager")
                expected.Add(new("*", "/alive", "-", "yes"));
        }
        AssertMatches(expected, endpoints.SelectMany(Describe));

        if (api == "UserManager")
        {
            using var response = await client.GetAsync("/alive", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }

        var provider = factory.Services.GetRequiredService<IAuthorizationPolicyProvider>();
        var schemes = await factory.Services.GetRequiredService<IAuthenticationSchemeProvider>().GetAllSchemesAsync();
        Assert.Equal(FirebaseHumanDefaults.AuthenticationScheme, Assert.Single(schemes).Name);
        foreach (var endpoint in endpoints.Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() is not null))
        {
            var data = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.All(data, item =>
            {
                Assert.True(string.IsNullOrEmpty(item.Roles), endpoint.DisplayName);
                Assert.True(string.IsNullOrEmpty(item.AuthenticationSchemes), endpoint.DisplayName);
                Assert.False(string.IsNullOrEmpty(item.Policy), endpoint.DisplayName);
            });
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null) continue;
            var policy = await AuthorizationPolicy.CombineAsync(provider, data);
            Assert.NotNull(policy);
            Assert.Equal(FirebaseHumanDefaults.AuthenticationScheme, Assert.Single(policy.AuthenticationSchemes));

            // 認証ミドルウェアが実際のHTTP操作をすべて401で遮断することも確認する。
            foreach (var operation in Describe(endpoint))
            {
                var path = Regex.Replace(operation.Path, @"\{[^}]+\}", match =>
                    match.Value.Contains(":guid") ? "00000000-0000-0000-0000-000000000001" : "1");
                using var request = new HttpRequestMessage(new HttpMethod(operation.Method), path);
                using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
                Assert.True(response.StatusCode == HttpStatusCode.Unauthorized,
                    $"{api} {operation.Method} {path}: {response.StatusCode}");
                using var legacyRequest = new HttpRequestMessage(new HttpMethod(operation.Method), path);
                legacyRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", legacyToken);
                using var legacyResponse = await client.SendAsync(legacyRequest, TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.Unauthorized, legacyResponse.StatusCode);
            }
        }

        // SwaggerはmiddlewareなのでEndpointDataSourceだけでは検査できない。
        foreach (var path in new[] { "/", "/swagger/v1/swagger.json" })
        {
            using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
            var status = environment == "Development"
                ? path == "/" ? HttpStatusCode.Redirect : HttpStatusCode.OK
                : HttpStatusCode.NotFound;
            Assert.Equal(status, response.StatusCode);
        }
    }

    private static Operation[] ReadManifest(string api) => File.ReadLines(
        Path.Combine(AppContext.BaseDirectory, "Authorization", "EndpointAuthorization.md"))
        .Where(line => line.StartsWith($"| {api} |", StringComparison.Ordinal))
        .Select(line => line.Split('|').Select(cell => cell.Trim().Trim('`')).ToArray())
        .Select(cells => new Operation(cells[2], cells[3], cells[4], cells[5])).ToArray();

    private static IEnumerable<Operation> Describe(RouteEndpoint endpoint)
    {
        var policies = string.Join('+', endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Select(data => data.Policy ?? "<default>").Distinct().Order(StringComparer.Ordinal));
        var path = "/" + (endpoint.RoutePattern.RawText ?? "").Trim('/');
        foreach (var method in endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"])
        {
            yield return new(method, path, policies.Length == 0 ? "-" : policies,
                endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null ? "no" : "yes");
        }
    }

    private static string[] Differences(IEnumerable<Operation> expected, IEnumerable<Operation> actual)
    {
        // 同じ操作の重複登録も検出するため、出現件数を比較する。
        var left = expected.GroupBy(row => row).ToDictionary(group => group.Key, group => group.Count());
        var right = actual.GroupBy(row => row).ToDictionary(group => group.Key, group => group.Count());
        return left.Keys.Union(right.Keys)
            .Where(row => left.GetValueOrDefault(row) != right.GetValueOrDefault(row))
            .Select(row => $"{row}: 期待件数={left.GetValueOrDefault(row)}, 実測件数={right.GetValueOrDefault(row)}")
            .Order(StringComparer.Ordinal).ToArray();
    }

    private static void AssertMatches(IEnumerable<Operation> expected, IEnumerable<Operation> actual)
    {
        var differences = Differences(expected, actual);
        Assert.True(differences.Length == 0, string.Join('\n', differences));
    }

    private sealed record Operation(string Method, string Path, string Policies, string Anonymous);
}
