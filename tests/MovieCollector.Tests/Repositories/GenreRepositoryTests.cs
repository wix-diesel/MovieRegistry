using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Repositories;

public class GenreRepositoryTests
{
    private static MovieDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<MovieDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        return new MovieDbContext(options);
    }

    private static GenreRepository CreateRepository(MovieDbContext db)
        => new(NullLogger<GenreRepository>.Instance, db);

    // GenreService は KeyNotFoundException のみを 404 として扱うため、
    // リポジトリが投げる例外の種類が一致していないと 400 が返ってしまう。
    [Fact]
    public async Task 存在しないジャンルの更新は_KeyNotFoundException_を投げる()
    {
        await using var db = CreateContext();
        var repository = CreateRepository(db);

        var act = () => repository.UpdateGenreAsync(new Genre { Id = 999, Name = "Missing" });

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task 存在しないジャンルの削除は_KeyNotFoundException_を投げる()
    {
        await using var db = CreateContext();
        var repository = CreateRepository(db);

        var act = () => repository.DeleteGenreAsync(999);

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task 既存ジャンルの更新は名前と更新日時を書き換える()
    {
        await using var db = CreateContext();
        // 更新で UpdatedAt が進んだことを検出できるよう、明らかに過去の値を入れておく
        var originalUpdatedAt = DateTime.UtcNow.AddDays(-1);
        db.Genres.Add(new Genre { Name = "Action", UpdatedAt = originalUpdatedAt });
        await db.SaveChangesAsync();
        var id = (await db.Genres.SingleAsync()).Id;

        var repository = CreateRepository(db);
        var updated = await repository.UpdateGenreAsync(new Genre { Id = id, Name = "Adventure" });

        updated.Name.Should().Be("Adventure");
        updated.UpdatedAt.Should().BeAfter(originalUpdatedAt);

        var stored = await db.Genres.SingleAsync();
        stored.Name.Should().Be("Adventure");
        stored.UpdatedAt.Should().BeAfter(originalUpdatedAt);
    }

    [Fact]
    public async Task 既存ジャンルの削除はレコードを取り除く()
    {
        await using var db = CreateContext();
        db.Genres.Add(new Genre { Name = "Action" });
        await db.SaveChangesAsync();
        var id = (await db.Genres.SingleAsync()).Id;

        var repository = CreateRepository(db);
        await repository.DeleteGenreAsync(id);

        (await db.Genres.CountAsync()).Should().Be(0);
    }
}
