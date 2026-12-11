using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MovieRegister.Options;
using MovieRegister.Services;
using MovieRegister.Tmdb;

namespace MovieRegister.Tests.Tmdb;

/// <summary>
/// <see cref="TmdbApiClient"/> のエンドポイント選択に関するテスト。
/// </summary>
public class TmdbApiClientTests
{
    /// <summary>ベース URL の末尾にスラッシュがなくても API バージョンを保持し、キーをログに出さない。</summary>
    [Theory]
    [InlineData("https://api.themoviedb.org/3", ExternalContentType.Movie, "/3/movie/230")]
    [InlineData("https://api.themoviedb.org/3/", ExternalContentType.Movie, "/3/movie/230")]
    [InlineData("https://api.themoviedb.org/3", ExternalContentType.Tv, "/3/tv/230")]
    [InlineData("https://api.themoviedb.org/3/", ExternalContentType.Tv, "/3/tv/230")]
    public async Task GetMovieAsync_UsesVersionedEndpointAndOmitsCredentialsFromLog(
        string baseUrl, ExternalContentType contentType, string expectedPath)
    {
        var handler = new StubHttpMessageHandler();
        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri(baseUrl) };
        var options = Microsoft.Extensions.Options.Options.Create(new TmdbOptions { ApiKey = "fixture-tmdb-key", Language = "ja-JP" });
        var logger = new Mock<ILogger<TmdbApiClient>>();
        var client = new TmdbApiClient(httpClient, options, logger.Object);

        await client.GetMovieAsync("230", CancellationToken.None, contentType);

        handler.LastRequestUri.Should().NotBeNull();
        handler.LastRequestUri!.AbsolutePath.Should().Be(expectedPath);
        handler.LastRequestUri.Query.Should().Contain("api_key=fixture-tmdb-key");
        var entry = logger.Invocations.Single(invocation => invocation.Method.Name == nameof(ILogger.Log));
        var message = entry.Arguments[2]?.ToString();
        message.Should().Be($"TMDB へリクエスト: {expectedPath}");
    }

    /// <summary>作品詳細の 404 を作品が見つからないエラーとして区別する。</summary>
    [Fact]
    public async Task GetMovieAsync_WhenTitleIsMissing_ThrowsTitleNotFound()
    {
        using var httpClient = new HttpClient(new StubHttpMessageHandler(HttpStatusCode.NotFound))
        {
            BaseAddress = new Uri("https://api.themoviedb.org/3/")
        };
        var options = Microsoft.Extensions.Options.Options.Create(new TmdbOptions());
        var client = new TmdbApiClient(httpClient, options, NullLogger<TmdbApiClient>.Instance);

        Func<Task> fetchMovie = () => client.GetMovieAsync("230", CancellationToken.None);
        Func<Task> fetchPerson = () => client.GetPersonAsync(230, CancellationToken.None);

        await fetchMovie.Should().ThrowExactlyAsync<TmdbTitleNotFoundException>();
        await fetchPerson.Should().ThrowExactlyAsync<HttpRequestException>();
    }

    private sealed class StubHttpMessageHandler(HttpStatusCode statusCode = HttpStatusCode.OK) : HttpMessageHandler
    {
        public Uri? LastRequestUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequestUri = request.RequestUri;
            var response = new HttpResponseMessage(statusCode)
            {
                Content = new StringContent("{\"id\":1,\"original_title\":\"dummy\",\"title\":\"dummy\"}")
            };
            return Task.FromResult(response);
        }
    }
}
