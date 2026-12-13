using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MovieCollector.Shared.Enums;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Integration;

/// <summary>放送予定の一括登録で映画IDが正しく解決されることを確認します。</summary>
public class MovieBroadcastImportTests
{
    private const string ImportPath = "/api/v1/movie-broadcasts/import";

    /// <summary>異なる種類のIDを同じ一括登録で使用でき、同じ映画の同じ放送は一度だけ保存されます。</summary>
    [Fact]
    public async Task ImportResolvesBothIdTypesAndSkipsDuplicateBroadcasts()
    {
        await using var factory = new MovieCollectorApiFactory();
        await SeedAsync(factory);
        using var client = factory.CreateTestClient("Writer");
        var items = new[] { Broadcast("""{"tmdbId": 550}"""), Broadcast("""{"movieId": 1}"""), Broadcast("""{"movieId": 2}""") };

        using var response = await client.PostAsJsonAsync(ImportPath, new { items });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<MovieBroadcastImportResultDto>();
        result.Should().BeEquivalentTo(new MovieBroadcastImportResultDto { ImportedCount = 2, SkippedCount = 1 });
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        var savedIds = await db.MovieBroadcastSchedules.OrderBy(b => b.MovieId).Select(b => b.MovieId).ToListAsync();
        savedIds.Should().Equal(1L, 2L);
    }

    /// <summary>登録済み映画と未登録映画が混在すると未登録行だけをスキップする。</summary>
    [Fact]
    public async Task ImportSkipsMissingMoviesWithoutDiscardingKnownRows()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new MovieCollectorApiFactory();
        await SeedAsync(factory);
        using var client = factory.CreateTestClient("Writer");
        var items = new[] { Broadcast("""{"movieId": 2}"""), Broadcast("""{"tmdbId": 1}"""), Broadcast("""{"movieId": 999}""") };

        using var response = await client.PostAsJsonAsync(ImportPath, new { items }, ct);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var result = await response.Content.ReadFromJsonAsync<MovieBroadcastImportResultDto>(ct);
        result.Should().BeEquivalentTo(new MovieBroadcastImportResultDto { ImportedCount = 1, SkippedCount = 2 });
    }

    /// <summary>無効なIDや映画を一意に特定できないIDがあれば、他の行も保存しません。</summary>
    [Theory]
    [InlineData("""{"tmdbId": 551}""", HttpStatusCode.BadRequest, "複数の映画")]
    [InlineData("""{"tmdbId": 550, "movieId": 1}""", HttpStatusCode.BadRequest, "いずれか一方")]
    [InlineData("{}", HttpStatusCode.BadRequest, "いずれか一方")]
    public async Task ImportRejectsInvalidOrUnresolvedIdsWithoutSaving(string movieKeyJson, HttpStatusCode status, string errorMessage)
    {
        await using var factory = new MovieCollectorApiFactory();
        await SeedAsync(factory);
        using var client = factory.CreateTestClient("Writer");
        var items = new[] { Broadcast("""{"movieId": 2}"""), Broadcast(movieKeyJson) };

        using var response = await client.PostAsJsonAsync(ImportPath, new { items });

        response.StatusCode.Should().Be(status);
        (await response.Content.ReadAsStringAsync()).Should().Contain(errorMessage);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        (await db.MovieBroadcastSchedules.AnyAsync()).Should().BeFalse();
    }

    private static JsonObject Broadcast(string movieKeyJson)
    {
        var item = JsonNode.Parse(movieKeyJson)!.AsObject();
        item["band"] = "BS";
        item["channelName"] = "映画チャンネル";
        item["startsAt"] = "2026-12-01T21:00:00+09:00";
        item["endsAt"] = "2026-12-01T23:00:00+09:00";
        return item;
    }

    private static async Task SeedAsync(MovieCollectorApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        await db.Database.EnsureCreatedAsync();
        db.Movies.AddRange(new Movie { Id = 1, Title = "映画1" }, new Movie { Id = 2, Title = "映画2" });
        db.Persons.Add(new Person { Id = 1, Name = "人物1" });
        db.ExternalIds.AddRange(
            new ExternalServiceId { MovieId = 1, Provider = ExternalProvider.Tmdb, ExternalId = "550" },
            new ExternalServiceId { MovieId = 1, Provider = ExternalProvider.Tmdb, ExternalId = "551" },
            new ExternalServiceId { MovieId = 2, Provider = ExternalProvider.Tmdb, ExternalId = "551" },
            new ExternalServiceId { MovieId = 2, Provider = ExternalProvider.Imdb, ExternalId = "1" },
            new ExternalServiceId { PersonId = 1, Provider = ExternalProvider.Tmdb, ExternalId = "1" });
        await db.SaveChangesAsync();
    }
}
