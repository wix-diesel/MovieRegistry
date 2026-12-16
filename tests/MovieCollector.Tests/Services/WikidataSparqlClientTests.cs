using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Infrastructures.Wikidata;
using MovieCollector.Shared.Enums;

namespace MovieCollector.Tests.Services;

public class WikidataSparqlClientTests
{
    /// <summary>SPARQL 応答を模したテスト用ハンドラー</summary>
    private sealed class StubHandler(HttpStatusCode statusCode, string body) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        public string? LastRequestBody { get; private set; }

        public HttpMethod? LastMethod { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            LastMethod = request.Method;
            LastRequestBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);

            return new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/sparql-results+json")
            };
        }
    }

    private static (WikidataSparqlClient Client, StubHandler Handler) CreateClient(
        string body,
        HttpStatusCode statusCode = HttpStatusCode.OK)
    {
        var handler = new StubHandler(statusCode, body);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Wikidata:SparqlEndpoint"] = "https://query.example/sparql"
            })
            .Build();

        var client = new WikidataSparqlClient(
            new HttpClient(handler),
            configuration,
            Options.Create(new WikidataLinkOptions { MaxRetryCount = 0 }),
            NullLogger<WikidataSparqlClient>.Instance);

        return (client, handler);
    }

    /// <summary>変数名と値の組から SPARQL の応答 JSON を組み立てる</summary>
    private static string BuildResponse(params Dictionary<string, string>[] rows)
    {
        var bindings = rows.Select(row =>
            "{" + string.Join(",", row.Select(pair => $"\"{pair.Key}\":{{\"value\":\"{pair.Value}\"}}")) + "}");

        return "{\"results\":{\"bindings\":[" + string.Join(",", bindings) + "]}}";
    }

    [Fact]
    public async Task LookupAsync_は映画の各サイトのリンクを組み立てる()
    {
        var body = BuildResponse(new Dictionary<string, string>
        {
            ["imdb"] = "tt0111161",
            ["item"] = "http://www.wikidata.org/entity/Q172241",
            ["article_ja"] = "https://ja.wikipedia.org/wiki/%E3%82%B7%E3%83%A7%E3%83%BC%E3%82%B7%E3%83%A3%E3%83%B3%E3%82%AF%E3%81%AE%E7%A9%BA%E3%81%AB",
            ["allcinema"] = "10909",
            ["allmovie"] = "v133417",
            ["rottentomatoes"] = "m/shawshank_redemption",
            ["metacritic"] = "movie/the-shawshank-redemption"
        });

        var (client, _) = CreateClient(body);

        var results = await client.LookupAsync(
            WikidataTargetKind.Movie,
            new[] { "tt0111161" },
            TestContext.Current.CancellationToken);

        results.Should().ContainSingle();
        var links = results![0].Links.ToDictionary(link => link.Provider);

        links[ExternalProvider.Wikidata].ExternalId.Should().Be("Q172241");
        links[ExternalProvider.Wikipedia].ExternalId.Should().Be("ショーシャンクの空に");
        links[ExternalProvider.Wikipedia].Url.Should().StartWith("https://ja.wikipedia.org/wiki/");
        links[ExternalProvider.Allcinema].Url.Should().Be("https://www.allcinema.net/cinema/10909");
        links[ExternalProvider.AllMovie].Url.Should().Be("https://www.allmovie.com/movie/-v133417");
        links[ExternalProvider.RottenTomatoes].Url.Should().Be("https://www.rottentomatoes.com/m/shawshank_redemption");
        links[ExternalProvider.Metacritic].Url.Should().Be("https://www.metacritic.com/movie/the-shawshank-redemption");
    }

    [Fact]
    public async Task LookupAsync_は人物のリンクを人物向けのURLで組み立てる()
    {
        var body = BuildResponse(new Dictionary<string, string>
        {
            ["imdb"] = "nm0000151",
            ["item"] = "http://www.wikidata.org/entity/Q48337",
            ["allcinema"] = "30503",
            ["allmovie"] = "p90514"
        });

        var (client, _) = CreateClient(body);

        var results = await client.LookupAsync(
            WikidataTargetKind.Person,
            new[] { "nm0000151" },
            TestContext.Current.CancellationToken);

        var links = results!.Single().Links.ToDictionary(link => link.Provider);
        links[ExternalProvider.Allcinema].Url.Should().Be("https://www.allcinema.net/person/30503");
        links[ExternalProvider.AllMovie].Url.Should().Be("https://www.allmovie.com/artist/p90514");
    }

    [Fact]
    public async Task LookupAsync_は日本語版がない場合に英語版の記事を採用する()
    {
        var body = BuildResponse(new Dictionary<string, string>
        {
            ["imdb"] = "tt0111161",
            ["item"] = "http://www.wikidata.org/entity/Q172241",
            ["article_en"] = "https://en.wikipedia.org/wiki/The_Shawshank_Redemption"
        });

        var (client, _) = CreateClient(body);

        var results = await client.LookupAsync(
            WikidataTargetKind.Movie,
            new[] { "tt0111161" },
            TestContext.Current.CancellationToken);

        var wikipedia = results!.Single().Links.Single(link => link.Provider == ExternalProvider.Wikipedia);
        wikipedia.ExternalId.Should().Be("The Shawshank Redemption");
        wikipedia.Url.Should().Be("https://en.wikipedia.org/wiki/The_Shawshank_Redemption");
    }

    [Fact]
    public async Task LookupAsync_は同じIMDbIDに複数の項目が対応する場合は採用しない()
    {
        var body = BuildResponse(
            new Dictionary<string, string>
            {
                ["imdb"] = "tt0111161",
                ["item"] = "http://www.wikidata.org/entity/Q1"
            },
            new Dictionary<string, string>
            {
                ["imdb"] = "tt0111161",
                ["item"] = "http://www.wikidata.org/entity/Q2"
            });

        var (client, _) = CreateClient(body);

        var results = await client.LookupAsync(
            WikidataTargetKind.Movie,
            new[] { "tt0111161" },
            TestContext.Current.CancellationToken);

        results.Should().BeEmpty();
    }

    [Fact]
    public async Task LookupAsync_はIMDbIDの形式を満たさない値を問い合わせに含めない()
    {
        var (client, handler) = CreateClient(BuildResponse());

        var results = await client.LookupAsync(
            WikidataTargetKind.Movie,
            new[] { "tt0111161", "\" } evil", "12345" },
            TestContext.Current.CancellationToken);

        results.Should().BeEmpty();
        handler.LastMethod.Should().Be(HttpMethod.Post);
        // 不正な値は VALUES 句へ入らない
        Uri.UnescapeDataString(handler.LastRequestBody ?? string.Empty).Should().Contain("\"tt0111161\"");
        Uri.UnescapeDataString(handler.LastRequestBody ?? string.Empty).Should().NotContain("evil");
    }

    [Fact]
    public async Task LookupAsync_は有効なIMDbIDが1件もない場合に問い合わせを行わない()
    {
        var (client, handler) = CreateClient(BuildResponse());

        var results = await client.LookupAsync(
            WikidataTargetKind.Movie,
            new[] { "invalid" },
            TestContext.Current.CancellationToken);

        results.Should().BeEmpty();
        handler.RequestCount.Should().Be(0);
    }

    [Fact]
    public async Task LookupAsync_は応答が異常な場合にnullを返す()
    {
        var (client, _) = CreateClient(string.Empty, HttpStatusCode.InternalServerError);

        var results = await client.LookupAsync(
            WikidataTargetKind.Movie,
            new[] { "tt0111161" },
            TestContext.Current.CancellationToken);

        results.Should().BeNull();
    }

    /// <summary>HTTP 429 の再試行回数には Wikidata クライアントの設定だけを適用する。</summary>
    [Fact]
    public async Task LookupAsyncUsesConfiguredRetryLimitForRateLimiting()
    {
        var handler = new StubHandler(HttpStatusCode.TooManyRequests, string.Empty);
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration["WikidataLink:MaxRetryCount"] = "0";
        builder.Services.ConfigureHttpClientDefaults(client => client.AddStandardResilienceHandler(options =>
        {
            options.Retry.Delay = TimeSpan.Zero;
            options.Retry.UseJitter = false;
        }));
        MovieRegistry.Catalog.API.Program.RegisterSyncServices(builder);
        builder.Services.AddHttpClient(nameof(IWikidataSparqlClient)).ConfigurePrimaryHttpMessageHandler(() => handler);
        using var host = builder.Build();

        var client = host.Services.GetRequiredService<IWikidataSparqlClient>();
        var result = await client.LookupAsync(WikidataTargetKind.Movie, ["tt0111161"], TestContext.Current.CancellationToken);

        result.Should().BeNull();
        handler.RequestCount.Should().Be(1);
    }
}
