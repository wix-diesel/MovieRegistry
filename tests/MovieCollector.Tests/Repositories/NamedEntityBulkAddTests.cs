using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Repositories;

/// <summary>
/// 名前をキーとするマスタデータの一括追加処理（ジャンル・タグ・制作会社で共通）の検証。
/// </summary>
public class NamedEntityBulkAddTests
{
    private static MovieDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<MovieDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        return new MovieDbContext(options);
    }

    [Fact]
    public async Task 未登録の名前はすべて新規追加される()
    {
        await using var db = CreateContext();

        var result = await NamedEntityBulkAdd.ExecuteAsync(
            db,
            db.Genres,
            new[] { new Genre { Name = "Action" }, new Genre { Name = "Comedy" } });

        result.Should().HaveCount(2);
        (await db.Genres.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task 既存と同名の場合は新規作成せず既存エンティティを返す()
    {
        await using var db = CreateContext();
        db.Genres.Add(new Genre { Name = "Action" });
        await db.SaveChangesAsync();
        var existingId = (await db.Genres.SingleAsync()).Id;

        var result = await NamedEntityBulkAdd.ExecuteAsync(
            db,
            db.Genres,
            new[] { new Genre { Name = "Action" }, new Genre { Name = "Drama" } });

        result.Should().HaveCount(2);
        result[0].Id.Should().Be(existingId);
        (await db.Genres.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task 入力内に同名が重複していても一件だけ追加する()
    {
        await using var db = CreateContext();

        var result = await NamedEntityBulkAdd.ExecuteAsync(
            db,
            db.Tags,
            new[] { new Tag { Name = "SF" }, new Tag { Name = "SF" } });

        result.Should().HaveCount(2);
        result[0].Should().BeSameAs(result[1]);
        (await db.Tags.CountAsync()).Should().Be(1);
    }

    // 同一入力内の重複判定はメモリ上で行うため、DB のコレーションに依存せず
    // 常に大文字小文字を区別しない。
    [Fact]
    public async Task 入力内の大文字小文字違いの同名も一件にまとめる()
    {
        await using var db = CreateContext();

        var result = await NamedEntityBulkAdd.ExecuteAsync(
            db,
            db.Tags,
            new[] { new Tag { Name = "SF" }, new Tag { Name = "sf" } });

        result.Should().HaveCount(2);
        result[0].Should().BeSameAs(result[1]);
        (await db.Tags.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task 名前が空または空白のみのエンティティは無視される()
    {
        await using var db = CreateContext();

        var result = await NamedEntityBulkAdd.ExecuteAsync(
            db,
            db.ProductionCompanies,
            new[]
            {
                new ProductionCompany { Name = "  " },
                new ProductionCompany { Name = string.Empty },
                new ProductionCompany { Name = "A24" },
            });

        result.Should().HaveCount(1);
        result[0].Name.Should().Be("A24");
        (await db.ProductionCompanies.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task 空の入力では保存を行わない()
    {
        await using var db = CreateContext();

        var result = await NamedEntityBulkAdd.ExecuteAsync(
            db,
            db.Tags,
            Array.Empty<Tag>());

        result.Should().BeEmpty();
        (await db.Tags.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task 入力が_null_の場合は空リストを返す()
    {
        await using var db = CreateContext();

        var result = await NamedEntityBulkAdd.ExecuteAsync<Tag>(db, db.Tags, null);

        result.Should().BeEmpty();
    }
}
