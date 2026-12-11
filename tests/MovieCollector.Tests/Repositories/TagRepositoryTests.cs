using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.Enums;

namespace MovieCollector.Tests.Repositories;

public class TagRepositoryTests
{
    private static MovieDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<MovieDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

        return new MovieDbContext(options);
    }

    private static TagRepository CreateRepository(MovieDbContext db)
        => new(NullLogger<TagRepository>.Instance, db);

    [Fact]
    public async Task GetTagsAsync_は指定した種別のタグのみを名称順で返す()
    {
        await using var db = CreateContext();
        db.Tags.AddRange(
            new Tag { Name = "Zeta", Kind = TagKind.Movie },
            new Tag { Name = "Alpha", Kind = TagKind.Movie },
            new Tag { Name = "Beta", Kind = TagKind.Person });
        await db.SaveChangesAsync();

        var repository = CreateRepository(db);
        var movieTags = await repository.GetTagsAsync(TagKind.Movie);

        movieTags.Select(t => t.Name).Should().Equal("Alpha", "Zeta");
    }

    [Fact]
    public async Task GetTagsAsync_は映画タグの割り当て件数をMovieTagsから集計する()
    {
        await using var db = CreateContext();
        var tag = new Tag { Name = "Action", Kind = TagKind.Movie };
        db.Tags.Add(tag);
        var movie1 = new Movie { Title = "M1", OriginalTitle = "M1" };
        var movie2 = new Movie { Title = "M2", OriginalTitle = "M2" };
        db.Movies.AddRange(movie1, movie2);
        await db.SaveChangesAsync();

        db.MovieTags.AddRange(
            new MovieTag { MovieId = movie1.Id, TagId = tag.Id },
            new MovieTag { MovieId = movie2.Id, TagId = tag.Id });
        await db.SaveChangesAsync();

        var repository = CreateRepository(db);
        var tags = await repository.GetTagsAsync(TagKind.Movie);

        tags.Single().AssignmentCount.Should().Be(2);
    }

    [Fact]
    public async Task GetTagsAsync_は人物タグの割り当て件数をPersonTagsから集計する()
    {
        await using var db = CreateContext();
        var tag = new Tag { Name = "Veteran", Kind = TagKind.Person };
        db.Tags.Add(tag);
        var person = new Person { Name = "P1" };
        db.Persons.Add(person);
        await db.SaveChangesAsync();

        db.PersonTags.Add(new PersonTag { PersonId = person.Id, TagId = tag.Id });
        await db.SaveChangesAsync();

        var repository = CreateRepository(db);
        var tags = await repository.GetTagsAsync(TagKind.Person);

        tags.Single().AssignmentCount.Should().Be(1);
    }

    [Fact]
    public async Task AddTagAsync_は同一種別内の大文字小文字違いの重複を拒否する()
    {
        await using var db = CreateContext();
        db.Tags.Add(new Tag { Name = "Action", Kind = TagKind.Movie });
        await db.SaveChangesAsync();

        var repository = CreateRepository(db);
        var act = () => repository.AddTagAsync(new Tag { Name = "action", Kind = TagKind.Movie });

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task AddTagAsync_は異なる種別であれば同名を許容する()
    {
        await using var db = CreateContext();
        db.Tags.Add(new Tag { Name = "Action", Kind = TagKind.Movie });
        await db.SaveChangesAsync();

        var repository = CreateRepository(db);
        var added = await repository.AddTagAsync(new Tag { Name = "Action", Kind = TagKind.Person });

        added.Id.Should().NotBe(0);
        added.Kind.Should().Be(TagKind.Person);
    }

    [Fact]
    public async Task UpdateTagAsync_は自分自身を重複判定から除外する()
    {
        await using var db = CreateContext();
        db.Tags.Add(new Tag { Name = "Action", Kind = TagKind.Movie });
        await db.SaveChangesAsync();
        var id = (await db.Tags.SingleAsync()).Id;

        var repository = CreateRepository(db);
        // 名称を変えない更新（自分自身との重複で失敗してはならない）
        var updated = await repository.UpdateTagAsync(new Tag { Id = id, Name = "Action", Kind = TagKind.Movie });

        updated.Name.Should().Be("Action");
    }

    [Fact]
    public async Task UpdateTagAsync_は同一種別内の他タグとの重複を拒否する()
    {
        await using var db = CreateContext();
        db.Tags.AddRange(
            new Tag { Name = "Action", Kind = TagKind.Movie },
            new Tag { Name = "Drama", Kind = TagKind.Movie });
        await db.SaveChangesAsync();
        var dramaId = (await db.Tags.SingleAsync(t => t.Name == "Drama")).Id;

        var repository = CreateRepository(db);
        var act = () => repository.UpdateTagAsync(new Tag { Id = dramaId, Name = "action", Kind = TagKind.Movie });

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task UpdateTagAsync_はKindを書き換えない()
    {
        await using var db = CreateContext();
        db.Tags.Add(new Tag { Name = "Action", Kind = TagKind.Movie });
        await db.SaveChangesAsync();
        var id = (await db.Tags.SingleAsync()).Id;

        var repository = CreateRepository(db);
        // Kind = Person を渡しても、登録済みの Kind（Movie）が維持されること
        var updated = await repository.UpdateTagAsync(new Tag { Id = id, Name = "Action Movies", Kind = TagKind.Person });

        updated.Kind.Should().Be(TagKind.Movie);
        (await db.Tags.SingleAsync()).Kind.Should().Be(TagKind.Movie);
    }

    [Fact]
    public async Task AddTagsAsync_は同一種別に既存の名称があれば既存レコードを返す()
    {
        await using var db = CreateContext();
        db.Tags.Add(new Tag { Name = "Action", Kind = TagKind.Movie });
        await db.SaveChangesAsync();
        var existingId = (await db.Tags.SingleAsync()).Id;

        var repository = CreateRepository(db);
        var result = await repository.AddTagsAsync(new[] { new Tag { Name = "Action" } }, TagKind.Movie);

        result.Single().Id.Should().Be(existingId);
        (await db.Tags.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task GetTagByIdAsync_は指定したIDのタグを返す()
    {
        await using var db = CreateContext();
        var tag = new Tag { Name = "Action", Kind = TagKind.Movie };
        db.Tags.Add(tag);
        await db.SaveChangesAsync();

        var result = await CreateRepository(db).GetTagByIdAsync(tag.Id);

        result.Name.Should().Be("Action");
        result.Kind.Should().Be(TagKind.Movie);
    }

    [Fact]
    public async Task GetTagByIdAsync_は存在しないIDでKeyNotFoundExceptionを投げる()
    {
        await using var db = CreateContext();
        var repository = CreateRepository(db);

        var act = async () => await repository.GetTagByIdAsync(999);

        await act.Should().ThrowAsync<KeyNotFoundException>();
    }

    [Fact]
    public async Task AddTagsAsync_は別種別に同名があれば新規作成する()
    {
        await using var db = CreateContext();
        db.Tags.Add(new Tag { Name = "Action", Kind = TagKind.Person });
        await db.SaveChangesAsync();

        var repository = CreateRepository(db);
        var result = await repository.AddTagsAsync(new[] { new Tag { Name = "Action" } }, TagKind.Movie);

        result.Single().Kind.Should().Be(TagKind.Movie);
        (await db.Tags.CountAsync()).Should().Be(2);
    }
}
