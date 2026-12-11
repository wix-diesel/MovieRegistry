using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Moq;
using MovieRegister.MovieRegisterApi;
using MovieRegister.Options;
using MovieRegister.Services;

namespace MovieRegister.Tests.MovieRegisterApi;

/// <summary>
/// <see cref="EntraIdAuthorizationHandler"/> のユニットテスト。
/// </summary>
public class EntraIdAuthorizationHandlerTests
{
    private static IOptions<AzureAdOptions> CreateOptions(bool enabled) =>
        Microsoft.Extensions.Options.Options.Create(new AzureAdOptions
        {
            Instance = "https://login.microsoftonline.com/",
            TenantId = "tenant-id",
            ClientId = "client-id",
            ClientSecret = "client-secret",
            Scope = "api://client-id/.default",
            Enabled = enabled
        });

    /// <summary>
    /// 認証が有効な場合、Authorization ヘッダーが Bearer トークンで設定されること。
    /// </summary>
    [Fact]
    public async Task SendAsync_WhenEnabled_SetsAuthorizationHeader()
    {
        // Arrange
        const string expectedToken = "test-access-token";

        var tokenProviderMock = new Mock<IEntraIdTokenProvider>();
        tokenProviderMock
            .Setup(p => p.GetAccessTokenAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(expectedToken);

        var handler = new EntraIdAuthorizationHandler(tokenProviderMock.Object, CreateOptions(true))
        {
            InnerHandler = new FakeHttpMessageHandler()
        };

        var httpClient = new HttpClient(handler);
        var request = new HttpRequestMessage(HttpMethod.Get, "https://example.com/api/test");

        // Act
        var response = await httpClient.SendAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        request.Headers.Authorization.Should().NotBeNull();
        request.Headers.Authorization!.Scheme.Should().Be("Bearer");
        request.Headers.Authorization.Parameter.Should().Be(expectedToken);
    }

    /// <summary>
    /// 認証が無効な場合、Authorization ヘッダーが設定されないこと。
    /// </summary>
    [Fact]
    public async Task SendAsync_WhenDisabled_DoesNotSetAuthorizationHeader()
    {
        // Arrange
        var tokenProviderMock = new Mock<IEntraIdTokenProvider>();

        var handler = new EntraIdAuthorizationHandler(tokenProviderMock.Object, CreateOptions(false))
        {
            InnerHandler = new FakeHttpMessageHandler()
        };

        var httpClient = new HttpClient(handler);
        var request = new HttpRequestMessage(HttpMethod.Get, "https://example.com/api/test");

        // Act
        var response = await httpClient.SendAsync(request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        request.Headers.Authorization.Should().BeNull();
        tokenProviderMock.Verify(p => p.GetAccessTokenAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// テスト用のダミー HttpMessageHandler。
    /// </summary>
    private sealed class FakeHttpMessageHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
