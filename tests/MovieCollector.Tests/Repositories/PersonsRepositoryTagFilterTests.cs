using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.Enums;

namespace MovieCollector.Tests.Repositories;

/// <summary>
/// PersonsRepository のタグ絞り込み（tagId）に関するテスト。
/// </summary>
public class PersonsRepositoryTagFilterTests
{
    private static MovieDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<MovieDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        return new MovieDbContext(options);
    }

    private static PersonsRepository CreateRepository(MovieDbContext db)
        => new(NullLogger<PersonsRepository>.Instance, db);

    /// <summary>
    /// タグ 1 件と、そのタグが付いた人物・付いていない人物を用意する。
    /// </summary>
    private static async Task<(long TagId, long TaggedPersonId)> SeedAsync(MovieDbContext db)
    {
        var tag = new Tag { Name = "Veteran", Kind = TagKind.Person };
        db.Tags.Add(tag);

        var tagged = new Person { Name = "タグ付き太郎" };
        var untagged = new Person { Name = "タグなし花子" };
        db.Persons.AddRange(tagged, untagged);
        await db.SaveChangesAsync();

        db.PersonTags.Add(new PersonTag { PersonId = tagged.Id, TagId = tag.Id });
        await db.SaveChangesAsync();

        return (tag.Id, tagged.Id);
    }

    [Fact]
    public async Task GetPersonsAsync_はtagIdで人物を絞り込む()
    {
        await using var db = CreateContext();
        var (tagId, taggedPersonId) = await SeedAsync(db);

        var persons = await CreateRepository(db).GetPersonsAsync(tagId: tagId);

        persons.Single().Id.Should().Be(taggedPersonId);
    }

    [Fact]
    public async Task GetPersonsAsync_はtagId未指定なら絞り込まない()
    {
        await using var db = CreateContext();
        await SeedAsync(db);

        var persons = await CreateRepository(db).GetPersonsAsync();

        persons.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetPersonCountAsync_はtagIdで件数を絞り込む()
    {
        await using var db = CreateContext();
        var (tagId, _) = await SeedAsync(db);

        var repository = CreateRepository(db);

        (await repository.GetPersonCountAsync(tagId)).Should().Be(1);
        (await repository.GetPersonCountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task SearchPersonsByNameAsync_はtagIdと名前検索を併用できる()
    {
        await using var db = CreateContext();
        var tag = new Tag { Name = "Veteran", Kind = TagKind.Person };
        db.Tags.Add(tag);

        // タグ付き・名前一致（ヒットする想定）
        var match = new Person { Name = "山田太郎" };
        // タグ付きだが名前不一致
        var taggedOnly = new Person { Name = "鈴木花子" };
        // 名前一致だがタグなし
        var nameOnly = new Person { Name = "山田次郎" };
        db.Persons.AddRange(match, taggedOnly, nameOnly);
        await db.SaveChangesAsync();

        db.PersonTags.AddRange(
            new PersonTag { PersonId = match.Id, TagId = tag.Id },
            new PersonTag { PersonId = taggedOnly.Id, TagId = tag.Id });
        await db.SaveChangesAsync();

        var repository = CreateRepository(db);

        var persons = await repository.SearchPersonsByNameAsync("山田", tagId: tag.Id);
        var count = await repository.GetSearchPersonCountAsync("山田", tag.Id);

        persons.Single().Id.Should().Be(match.Id);
        count.Should().Be(1);
    }
}
