using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.Enums;

namespace MovieCollector.Tests.Repositories;

/// <summary>
/// MovieRepository のタグ絞り込み（tagId）に関するテスト。
/// </summary>
public class MovieRepositoryTagFilterTests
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

    /// <summary>
    /// タグ 1 件と、そのタグが付いた映画・付いていない映画を用意する。
    /// </summary>
    private static async Task<(long TagId, long TaggedMovieId)> SeedAsync(MovieDbContext db)
    {
        var tag = new Tag { Name = "Action", Kind = TagKind.Movie };
        db.Tags.Add(tag);

        var tagged = new Movie { Title = "タグ付き", OriginalTitle = "Tagged" };
        var untagged = new Movie { Title = "タグなし", OriginalTitle = "Untagged" };
        db.Movies.AddRange(tagged, untagged);
        await db.SaveChangesAsync();

        db.MovieTags.Add(new MovieTag { MovieId = tagged.Id, TagId = tag.Id });
        await db.SaveChangesAsync();

        return (tag.Id, tagged.Id);
    }

    [Fact]
    public async Task GetMoviesAsync_はtagIdで映画を絞り込む()
    {
        await using var db = CreateContext();
        var (tagId, taggedMovieId) = await SeedAsync(db);

        var result = await CreateRepository(db).GetMoviesAsync(tagId: tagId);

        result.TotalCount.Should().Be(1);
        result.Items.Single().Id.Should().Be(taggedMovieId);
    }

    [Fact]
    public async Task GetMoviesAsync_はtagId未指定なら絞り込まない()
    {
        await using var db = CreateContext();
        await SeedAsync(db);

        var result = await CreateRepository(db).GetMoviesAsync();

        result.TotalCount.Should().Be(2);
    }

    [Fact]
    public async Task GetMoviesAsync_は該当のないタグIDで空を返す()
    {
        await using var db = CreateContext();
        var (tagId, _) = await SeedAsync(db);

        var result = await CreateRepository(db).GetMoviesAsync(tagId: tagId + 999);

        result.TotalCount.Should().Be(0);
        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task SearchMoviesByTitleAsync_はtagIdとタイトル検索を併用できる()
    {
        await using var db = CreateContext();
        var tag = new Tag { Name = "Action", Kind = TagKind.Movie };
        db.Tags.Add(tag);

        // タグ付き・タイトル一致（ヒットする想定）
        var match = new Movie { Title = "怒りの逃亡者", OriginalTitle = "Fury Road" };
        // タグ付きだがタイトル不一致
        var taggedOnly = new Movie { Title = "静かな夜", OriginalTitle = "Silent Night" };
        // タイトル一致だがタグなし
        var titleOnly = new Movie { Title = "怒りの記憶", OriginalTitle = "Fury Memory" };
        db.Movies.AddRange(match, taggedOnly, titleOnly);
        await db.SaveChangesAsync();

        db.MovieTags.AddRange(
            new MovieTag { MovieId = match.Id, TagId = tag.Id },
            new MovieTag { MovieId = taggedOnly.Id, TagId = tag.Id });
        await db.SaveChangesAsync();

        var result = await CreateRepository(db).SearchMoviesByTitleAsync("怒り", tagId: tag.Id);

        result.TotalCount.Should().Be(1);
        result.Items.Single().Id.Should().Be(match.Id);
    }
}
