using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.Enums;

namespace MovieCollector.Tests.Repositories;

public class ExternalLinkRepositoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 8, 16, 0, 0, 0, TimeSpan.Zero);

    /// <summary>テスト用の固定時刻プロバイダー</summary>
    private sealed class TestTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private static MovieDbContext CreateContext()
        => new(new DbContextOptionsBuilder<MovieDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options);

    private static ExternalLinkRepository CreateRepository(MovieDbContext context)
        => new(context, new TestTimeProvider(Now));

    private static Movie CreateMovie(string title, params ExternalServiceId[] externalIds)
    {
        var movie = new Movie { Title = title, OriginalTitle = title };
        movie.ExternalIds.AddRange(externalIds);
        return movie;
    }

    private static ExternalServiceId ExternalId(ExternalProvider provider, string externalId, string? url = null)
        => new() { Provider = provider, ExternalId = externalId, Url = url };

    [Fact]
    public async Task GetUnresolvedTargetsAsync_はIMDbIDを持ち表示用リンクがない映画のみを返す()
    {
        await using var db = CreateContext();
        var target = CreateMovie("対象", ExternalId(ExternalProvider.Imdb, "tt0000001"));
        var resolved = CreateMovie("解決済み",
            ExternalId(ExternalProvider.Imdb, "tt0000002"),
            ExternalId(ExternalProvider.Wikipedia, "記事"));
        var withoutImdb = CreateMovie("IMDbなし", ExternalId(ExternalProvider.Tmdb, "1"));
        db.Movies.AddRange(target, resolved, withoutImdb);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var targets = await CreateRepository(db)
            .GetUnresolvedTargetsAsync(WikidataTargetKind.Movie, 100, TestContext.Current.CancellationToken);

        targets.Should().ContainSingle();
        targets[0].EntityId.Should().Be(target.Id);
        targets[0].ImdbId.Should().Be("tt0000001");
    }

    [Fact]
    public async Task GetUnresolvedTargetsAsync_はWikidataIDだけを持つ映画を対象に残す()
    {
        // 登録時に TMDB から Wikidata ID だけが先に紐づく場合、表示用リンクは未取得のため対象に残す必要がある
        await using var db = CreateContext();
        var wikidataOnly = CreateMovie("QIDのみ",
            ExternalId(ExternalProvider.Imdb, "tt0000001"),
            ExternalId(ExternalProvider.Wikidata, "Q1"));
        db.Movies.Add(wikidataOnly);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var targets = await CreateRepository(db)
            .GetUnresolvedTargetsAsync(WikidataTargetKind.Movie, 100, TestContext.Current.CancellationToken);

        targets.Should().ContainSingle();
        targets[0].EntityId.Should().Be(wikidataOnly.Id);
    }

    [Theory]
    [InlineData(ExternalProvider.Wikipedia)]
    [InlineData(ExternalProvider.Allcinema)]
    [InlineData(ExternalProvider.AllMovie)]
    [InlineData(ExternalProvider.RottenTomatoes)]
    [InlineData(ExternalProvider.Metacritic)]
    public async Task GetUnresolvedTargetsAsync_は表示用リンクを1つでも持つ映画を除外する(ExternalProvider provider)
    {
        await using var db = CreateContext();
        var movie = CreateMovie("解決済み",
            ExternalId(ExternalProvider.Imdb, "tt0000001"),
            ExternalId(provider, "id"));
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var targets = await CreateRepository(db)
            .GetUnresolvedTargetsAsync(WikidataTargetKind.Movie, 100, TestContext.Current.CancellationToken);

        targets.Should().BeEmpty();
    }

    [Fact]
    public async Task GetUnresolvedTargetsAsync_は人物についても同じ条件で返す()
    {
        await using var db = CreateContext();
        var target = new Person { Name = "対象" };
        target.ExternalIds.Add(ExternalId(ExternalProvider.Imdb, "nm0000001"));
        // Wikidata ID だけでは解決済みとみなさない
        var wikidataOnly = new Person { Name = "QIDのみ" };
        wikidataOnly.ExternalIds.Add(ExternalId(ExternalProvider.Imdb, "nm0000003"));
        wikidataOnly.ExternalIds.Add(ExternalId(ExternalProvider.Wikidata, "Q3"));
        var resolved = new Person { Name = "解決済み" };
        resolved.ExternalIds.Add(ExternalId(ExternalProvider.Imdb, "nm0000002"));
        resolved.ExternalIds.Add(ExternalId(ExternalProvider.Allcinema, "30503"));
        db.Persons.AddRange(target, wikidataOnly, resolved);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var targets = await CreateRepository(db)
            .GetUnresolvedTargetsAsync(WikidataTargetKind.Person, 100, TestContext.Current.CancellationToken);

        targets.Select(t => t.ImdbId).Should().BeEquivalentTo(new[] { "nm0000001", "nm0000003" });
    }

    [Fact]
    public async Task UpsertLinksAsync_は新規のリンクを追加する()
    {
        await using var db = CreateContext();
        var movie = CreateMovie("映画", ExternalId(ExternalProvider.Imdb, "tt0000001"));
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var links = new[]
        {
            new ResolvedExternalLink(ExternalProvider.Wikidata, "Q1", "https://www.wikidata.org/wiki/Q1"),
            new ResolvedExternalLink(ExternalProvider.Wikipedia, "記事", "https://ja.wikipedia.org/wiki/x")
        };

        var result = await CreateRepository(db)
            .UpsertLinksAsync(WikidataTargetKind.Movie, movie.Id, links, TestContext.Current.CancellationToken);

        result.SavedCount.Should().Be(2);

        var saved = await db.ExternalIds
            .Where(e => e.MovieId == movie.Id)
            .ToListAsync(TestContext.Current.CancellationToken);
        saved.Should().HaveCount(3);
        saved.Single(e => e.Provider == ExternalProvider.Wikidata).Url.Should().Be("https://www.wikidata.org/wiki/Q1");
    }

    [Fact]
    public async Task UpsertLinksAsync_は同じ値のリンクを再保存しない()
    {
        await using var db = CreateContext();
        var movie = CreateMovie("映画",
            ExternalId(ExternalProvider.Wikidata, "Q1", "https://www.wikidata.org/wiki/Q1"));
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await CreateRepository(db).UpsertLinksAsync(
            WikidataTargetKind.Movie,
            movie.Id,
            new[] { new ResolvedExternalLink(ExternalProvider.Wikidata, "Q1", "https://www.wikidata.org/wiki/Q1") },
            TestContext.Current.CancellationToken);

        result.SavedCount.Should().Be(0);
    }

    [Fact]
    public async Task UpsertLinksAsync_は値が変わった既存リンクを更新する()
    {
        await using var db = CreateContext();
        var movie = CreateMovie("映画",
            ExternalId(ExternalProvider.Wikipedia, "旧記事", "https://ja.wikipedia.org/wiki/old"));
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await CreateRepository(db).UpsertLinksAsync(
            WikidataTargetKind.Movie,
            movie.Id,
            new[] { new ResolvedExternalLink(ExternalProvider.Wikipedia, "新記事", "https://ja.wikipedia.org/wiki/new") },
            TestContext.Current.CancellationToken);

        result.SavedCount.Should().Be(1);

        var saved = await db.ExternalIds
            .SingleAsync(e => e.MovieId == movie.Id, TestContext.Current.CancellationToken);
        saved.ExternalId.Should().Be("新記事");
        saved.UpdatedAt.Should().Be(Now.UtcDateTime);
    }

    [Fact]
    public async Task UpsertLinksAsync_は人物のリンクをPersonIdに紐づけて保存する()
    {
        await using var db = CreateContext();
        var person = new Person { Name = "人物" };
        db.Persons.Add(person);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await CreateRepository(db).UpsertLinksAsync(
            WikidataTargetKind.Person,
            person.Id,
            new[] { new ResolvedExternalLink(ExternalProvider.Wikidata, "Q1", "https://www.wikidata.org/wiki/Q1") },
            TestContext.Current.CancellationToken);

        var saved = await db.ExternalIds
            .SingleAsync(e => e.PersonId == person.Id, TestContext.Current.CancellationToken);
        saved.MovieId.Should().BeNull();
        saved.Provider.Should().Be(ExternalProvider.Wikidata);
    }
}
