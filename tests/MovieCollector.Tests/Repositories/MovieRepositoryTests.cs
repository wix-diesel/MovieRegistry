using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Repositories;

public class MovieRepositoryTests
{
    private static MovieDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<MovieDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        return new MovieDbContext(options);
    }

    private static MovieRepository CreateRepository(MovieDbContext db)
        => new(NullLogger<MovieRepository>.Instance, db);

    [Fact]
    public async Task 空白区切りの複数キーワードは_AND検索として絞り込まれる()
    {
        await using var db = CreateContext();
        db.Movies.AddRange(
            new Movie { Title = "劇場版 鬼滅の刃 無限列車編", OriginalTitle = "Demon Slayer" },
            new Movie { Title = "鬼滅の刃 遊郭編", OriginalTitle = "Demon Slayer Entertainment District" },
            new Movie { Title = "無限列車", OriginalTitle = "Infinite Train" });
        await db.SaveChangesAsync();

        var repository = CreateRepository(db);
        var result = await repository.SearchMoviesByTitleAsync("鬼滅 無限列車");

        result.TotalCount.Should().Be(1);
        result.Items.Single().Title.Should().Be("劇場版 鬼滅の刃 無限列車編");
    }

    [Fact]
    public async Task キーワードが1件もヒットしない場合は結果が空になる()
    {
        await using var db = CreateContext();
        db.Movies.Add(new Movie { Title = "鬼滅の刃", OriginalTitle = "Demon Slayer" });
        await db.SaveChangesAsync();

        var repository = CreateRepository(db);
        var result = await repository.SearchMoviesByTitleAsync("鬼滅 存在しないキーワード");

        result.TotalCount.Should().Be(0);
        result.Items.Should().BeEmpty();
    }
}
