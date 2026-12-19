using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;

namespace MovieCollector.Tests.Services;

/// <summary>実際のリレーショナル DB で ID 解決と所有登録を検証します。</summary>
public class OwnershipImportTests : IAsyncLifetime
{
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _otherUserId = Guid.NewGuid();
    private SqliteConnection _connection = null!;
    private DbContextOptions<MovieDbContext> _options = null!;
    private static readonly DateTime OriginalDate = new(2020, 1, 2, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>映画と所有情報を用意します。</summary>
    public async ValueTask InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync(TestContext.Current.CancellationToken);
        _options = new DbContextOptionsBuilder<MovieDbContext>().UseSqlite(_connection).Options;
        await using var db = new MovieDbContext(_options);
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
        db.Movies.AddRange(
            new Movie { Id = 1, Title = "所有済み" },
            new Movie { Id = 2, Title = "登録対象", ReleasedDate = new DateOnly(1999, 1, 1), ExternalIds =
            [
                new() { Provider = ExternalProvider.Tmdb, ExternalId = "550" },
                new() { Provider = ExternalProvider.Imdb, ExternalId = "tt0137523" },
            ] },
            new Movie { Id = 3, Title = "競合A", ExternalIds = [new() { Provider = ExternalProvider.Tmdb, ExternalId = "999" }] },
            new Movie { Id = 4, Title = "競合B", ExternalIds = [new() { Provider = ExternalProvider.Tmdb, ExternalId = "999" }] },
            new Movie { Id = 9007199254740993, Title = "大きな内部ID" });
        db.UserMovieOwnerships.AddRange(
            new UserMovieOwnership { UserId = _userId, MovieId = 1, CreatedAt = OriginalDate, UpdatedAt = OriginalDate },
            new UserMovieOwnership { UserId = _otherUserId, MovieId = 2 });
        db.UserMovieMemos.AddRange(
            new UserMovieMemo { UserId = _userId, MovieId = 1, Memo = "保持するメモ" },
            new UserMovieMemo { UserId = _otherUserId, MovieId = 2, Memo = "他ユーザーのメモ" });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>接続を破棄します。</summary>
    public async ValueTask DisposeAsync() => await _connection.DisposeAsync();

    private static UserMovieOwnershipService CreateService(MovieDbContext db) => new(
        NullLogger<UserMovieOwnershipService>.Instance,
        new UserMovieOwnershipRepository(db), Mock.Of<IMovieService>(), new UserMovieOwnershipMapper(),
        new MovieRepository(NullLogger<MovieRepository>.Instance, db));

    private static OwnershipImportItemDto Item(int index, string source, string id) =>
        new() { InputIndex = index, Source = source, Id = id };

    /// <summary>全種別の解決と各エラーを区別し、確認では DB を変更しません。</summary>
    [Fact]
    public async Task Preview_各種IDと重複とエラーを判定する()
    {
        await using var db = new MovieDbContext(_options);
        var result = await CreateService(db).PreviewImportAsync(_userId,
        [
            Item(0, "Registry", "1"), Item(1, "Tmdb", "550"), Item(2, "Imdb", "TT0137523"),
            Item(3, "Registry", "88"), Item(4, "Imdb", "123"), Item(5, "Tmdb", "999"),
            Item(6, "Registry", "9007199254740993"), Item(7, "Registry", "9223372036854775808"),
            Item(8, "Unknown", "550"), Item(9, "Tmdb", "-1"),
        ]);

        result.IsSuccessful.Should().BeTrue();
        result.Value.Select(r => r.Status).Should().Equal(
            "AlreadyOwned", "Ready", "Duplicate", "NotFound", "Invalid", "Ambiguous", "Ready", "Invalid", "Invalid", "Invalid");
        result.Value[1].ReleaseYear.Should().Be(1999);
        result.Value[2].DuplicateOf.Should().Be(1);
        result.Value[6].MovieId.Should().Be("9007199254740993");
        (await db.UserMovieOwnerships.CountAsync(TestContext.Current.CancellationToken)).Should().Be(2);
    }

    /// <summary>未所有分だけを追加し、再送しても既存情報を変更しません。</summary>
    [Fact]
    public async Task Add_未登録映画を拒否し既存メモと日時を保持する()
    {
        await using var db = new MovieDbContext(_options);
        var service = CreateService(db);
        OwnershipImportItemDto[] items =
        [Item(0, "Registry", "1"), Item(1, "Tmdb", "550"), Item(2, "Imdb", "tt0137523"), Item(3, "Registry", "88")];
        var result = await service.AddImportAsync(_userId, items);
        result.IsSuccessful.Should().BeTrue();
        result.Value.Select(r => r.Status).Should().Equal("AlreadyOwned", "Added", "Duplicate", "NotFound");

        var added = await db.UserMovieOwnerships.AsNoTracking().SingleAsync(o => o.UserId == _userId && o.MovieId == 2, TestContext.Current.CancellationToken);
        var repeated = await service.AddImportAsync(_userId, items);
        repeated.Value.Select(r => r.Status).Should().Equal("AlreadyOwned", "AlreadyOwned", "Duplicate", "NotFound");
        var existing = await db.UserMovieOwnerships.AsNoTracking().SingleAsync(o => o.UserId == _userId && o.MovieId == 1, TestContext.Current.CancellationToken);
        (await db.UserMovieMemos.SingleAsync(o => o.UserId == _userId, TestContext.Current.CancellationToken)).Memo.Should().Be("保持するメモ");
        existing.CreatedAt.Should().Be(OriginalDate);
        existing.UpdatedAt.Should().Be(OriginalDate);
        var afterRepeat = await db.UserMovieOwnerships.AsNoTracking().SingleAsync(o => o.UserId == _userId && o.MovieId == 2, TestContext.Current.CancellationToken);
        afterRepeat.UpdatedAt.Should().Be(added.UpdatedAt);
        (await db.UserMovieMemos.SingleAsync(o => o.UserId == _otherUserId, TestContext.Current.CancellationToken)).Memo.Should().Be("他ユーザーのメモ");
        (await db.Movies.CountAsync(TestContext.Current.CancellationToken)).Should().Be(5);
    }

    /// <summary>確認後の所有登録・映画削除を確定時に再確認します。</summary>
    [Fact]
    public async Task Add_確認後に変更された状態を再確認する()
    {
        await using var db = new MovieDbContext(_options);
        var service = CreateService(db);
        OwnershipImportItemDto[] items = [Item(0, "Registry", "2"), Item(1, "Registry", "3")];
        (await service.PreviewImportAsync(_userId, items)).Value.Should().OnlyContain(r => r.Status == "Ready");
        await new UserMovieOwnershipRepository(db).UpsertAsync(new UserMovieOwnership { UserId = _userId, MovieId = 2 });
        db.UserMovieMemos.Add(new UserMovieMemo { UserId = _userId, MovieId = 2, Memo = "確認後のメモ" });
        db.Movies.Remove(await db.Movies.SingleAsync(m => m.Id == 3, TestContext.Current.CancellationToken));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var result = await service.AddImportAsync(_userId, items);
        result.Value.Select(r => r.Status).Should().Equal("AlreadyOwned", "NotFound");
        (await db.UserMovieMemos.SingleAsync(o => o.UserId == _userId && o.MovieId == 2, TestContext.Current.CancellationToken)).Memo.Should().Be("確認後のメモ");
    }

    /// <summary>保存途中の例外では、追加対象全体をロールバックします。</summary>
    [Fact]
    public async Task Add_保存失敗時は全追加をロールバックする()
    {
        var options = new DbContextOptionsBuilder<MovieDbContext>(_options).AddInterceptors(new FailAfterSaveInterceptor()).Options;
        await using (var db = new MovieDbContext(options))
        {
            var result = await CreateService(db).AddImportAsync(_userId,
                [Item(0, "Registry", "2"), Item(1, "Registry", "3")]);
            result.IsSuccessful.Should().BeFalse();
        }
        await using var verification = new MovieDbContext(_options);
        (await verification.UserMovieOwnerships.CountAsync(o => o.UserId == _userId, TestContext.Current.CancellationToken)).Should().Be(1);
    }

    private sealed class FailAfterSaveInterceptor : SaveChangesInterceptor
    {
        /// <summary>保存後かつコミット前の障害を再現します。</summary>
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("保存障害のテスト");
    }
}
