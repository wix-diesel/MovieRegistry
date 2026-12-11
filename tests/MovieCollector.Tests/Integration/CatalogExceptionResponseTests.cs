using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DotNext;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;

namespace MovieCollector.Tests.Integration;

/// <summary>Catalog API の障害時にも公開応答が汎用の JSON エラーになることを確認する。</summary>
public sealed class CatalogExceptionResponseTests
{
    /// <summary>テーブルのない DB を参照した場合に、例外の詳細を含まない 500 応答を返すことを確認する。</summary>
    [Theory]
    [InlineData("/api/v1/series")]
    [InlineData("/api/v1/persons/count")]
    public async Task DatabaseFailureReturnsProblemDetails(string path)
    {
        await using var factory = new MovieCollectorApiFactory();
        using var client = factory.CreateTestClient("User");
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        await AssertProblemDetailsAsync(response, HttpStatusCode.InternalServerError);
    }

    /// <summary>EF Core の更新例外と内包された DB 例外は 500 とし、通常の 400 は維持する。</summary>
    [Theory]
    [InlineData("update", HttpStatusCode.InternalServerError)]
    [InlineData("wrapped-update", HttpStatusCode.InternalServerError)]
    [InlineData("wrapped-provider", HttpStatusCode.InternalServerError)]
    [InlineData("validation", HttpStatusCode.BadRequest)]
    public async Task SeriesFailureUsesExpectedProblemDetailsStatus(string failure, HttpStatusCode expectedStatus)
    {
        Exception exception = failure switch
        {
            "update" => new DbUpdateException("テスト用の更新エラー"),
            "wrapped-update" => new InvalidOperationException("テスト用のラッパー",
                new DbUpdateException("テスト用の更新エラー", new SqliteException("テスト用の DB エラー", 1))),
            "wrapped-provider" => new InvalidOperationException("テスト用のラッパー",
                new InvalidOperationException("テスト用の中間ラッパー", new SqliteException("テスト用の DB エラー", 1))),
            "validation" => new ArgumentException("テスト用の入力エラー"),
            _ => throw new ArgumentOutOfRangeException(nameof(failure)),
        };
        var series = new Mock<ISeriesService>();
        series.Setup(service => service.GetSeriesAsync())
            .ReturnsAsync(Result.FromException<List<SeriesDTO>>(exception));
        await using var factory = new MovieCollectorApiFactory();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<ISeriesService>();
            services.AddSingleton(series.Object);
        }));
        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "User");

        using var response = await client.GetAsync("/api/v1/series", TestContext.Current.CancellationToken);

        await AssertProblemDetailsAsync(response, expectedStatus);
    }

    private static async Task AssertProblemDetailsAsync(HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal((int)expectedStatus, body.RootElement.GetProperty("status").GetInt32());
        Assert.False(body.RootElement.TryGetProperty("detail", out _));
        Assert.False(body.RootElement.TryGetProperty("targetSite", out _));
    }
}
