using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;

namespace MovieCollector.Tests.Services;

public class TagServiceTests
{
    private static (TagService Service, MovieDbContext Db) CreateService()
    {
        var options = new DbContextOptionsBuilder<MovieDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var db = new MovieDbContext(options);
        var repo = new TagRepository(NullLogger<TagRepository>.Instance, db);
        var service = new TagService(NullLogger<TagService>.Instance, repo, new TagMapper());
        return (service, db);
    }

    [Fact]
    public async Task AddTagAsync_は前後の空白を除去して保存する()
    {
        var (service, db) = CreateService();
        await using var _ = db;

        var result = await service.AddTagAsync(new TagDto { Name = "  Action  " }, TagKind.Movie);

        result.IsSuccessful.Should().BeTrue();
        result.Value.Name.Should().Be("Action");
    }

    [Fact]
    public async Task AddTagAsync_は空白のみの名称を拒否する()
    {
        var (service, db) = CreateService();
        await using var _ = db;

        var result = await service.AddTagAsync(new TagDto { Name = "   " }, TagKind.Movie);

        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<ArgumentException>();
    }

    [Fact]
    public async Task AddTagAsync_はTrim後51文字を拒否する()
    {
        var (service, db) = CreateService();
        await using var _ = db;

        var result = await service.AddTagAsync(new TagDto { Name = new string('あ', 51) }, TagKind.Movie);

        result.IsSuccessful.Should().BeFalse();
    }

    [Fact]
    public async Task AddTagAsync_はTrim後50文字を許容する()
    {
        var (service, db) = CreateService();
        await using var _ = db;

        var result = await service.AddTagAsync(new TagDto { Name = new string('あ', 50) }, TagKind.Movie);

        result.IsSuccessful.Should().BeTrue();
    }

    [Fact]
    public async Task AddTagAsync_は指定した種別で保存する()
    {
        var (service, db) = CreateService();
        await using var _ = db;

        var result = await service.AddTagAsync(new TagDto { Name = "Veteran" }, TagKind.Person);

        result.IsSuccessful.Should().BeTrue();
        result.Value.Kind.Should().Be(TagKind.Person);
    }

    [Fact]
    public async Task UpdateTagAsync_はKindを書き換えない()
    {
        var (service, db) = CreateService();
        await using var _ = db;

        var added = await service.AddTagAsync(new TagDto { Name = "Action" }, TagKind.Movie);
        // 更新 DTO の Kind は既定値（Movie）が入るだけで意味を持たない想定だが、
        // ここでは意図的に別の値を入れてもサービスが無視することを確認する
        var updated = await service.UpdateTagAsync(new TagDto { Id = added.Value.Id, Name = "Action Movies", Kind = TagKind.Person });

        updated.IsSuccessful.Should().BeTrue();
        updated.Value.Kind.Should().Be(TagKind.Movie);
    }

    [Fact]
    public async Task UpdateTagAsync_は名称を変えない更新を許容する()
    {
        var (service, db) = CreateService();
        await using var _ = db;

        var added = await service.AddTagAsync(new TagDto { Name = "Action" }, TagKind.Movie);
        var updated = await service.UpdateTagAsync(new TagDto { Id = added.Value.Id, Name = "Action" });

        updated.IsSuccessful.Should().BeTrue();
    }

    [Fact]
    public async Task UpdateTagAsync_は存在しないIDでKeyNotFoundExceptionを返す()
    {
        var (service, db) = CreateService();
        await using var _ = db;

        var result = await service.UpdateTagAsync(new TagDto { Id = 999, Name = "Missing" });

        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<KeyNotFoundException>();
    }

    [Fact]
    public async Task GetTagByIdAsync_は登録済みのタグを返す()
    {
        var (service, db) = CreateService();
        await using var _ = db;

        var added = await service.AddTagAsync(new TagDto { Name = "Action" }, TagKind.Movie);
        var result = await service.GetTagByIdAsync(added.Value.Id);

        result.IsSuccessful.Should().BeTrue();
        result.Value.Name.Should().Be("Action");
        result.Value.Kind.Should().Be(TagKind.Movie);
    }

    [Fact]
    public async Task GetTagByIdAsync_は存在しないIDでKeyNotFoundExceptionを返す()
    {
        var (service, db) = CreateService();
        await using var _ = db;

        var result = await service.GetTagByIdAsync(999);

        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<KeyNotFoundException>();
    }

    [Fact]
    public async Task DeleteTagAsync_は_Result_bool_を返す()
    {
        var (service, db) = CreateService();
        await using var _ = db;

        var added = await service.AddTagAsync(new TagDto { Name = "Action" }, TagKind.Movie);
        var deleted = await service.DeleteTagAsync(added.Value.Id);

        deleted.IsSuccessful.Should().BeTrue();
        deleted.Value.Should().BeTrue();
    }
}
