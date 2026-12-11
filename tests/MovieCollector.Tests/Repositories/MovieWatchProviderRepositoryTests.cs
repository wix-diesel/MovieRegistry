using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.Enums;

namespace MovieCollector.Tests.Repositories;

/// <summary>
/// 配信情報リポジトリのテスト。全置換が明示的トランザクションで確定することを検証するため、
/// トランザクションを無視する InMemory ではなく SQLite のインメモリ DB を使う。
/// </summary>
public class MovieWatchProviderRepositoryTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 8, 16, 0, 0, 0, DateTimeKind.Utc);

    private SqliteConnection _connection = null!;
    private DbContextOptions<MovieDbContext> _options = null!;

    public async ValueTask InitializeAsync()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        await _connection.OpenAsync(TestContext.Current.CancellationToken);

        _options = new DbContextOptionsBuilder<MovieDbContext>()
            .UseSqlite(_connection)
            .Options;

        await using var db = new MovieDbContext(_options);
        await db.Database.EnsureCreatedAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync();
    }

    private MovieDbContext CreateContext() => new(_options);

    private static Movie CreateMovie(string title, string? tmdbId)
    {
        var movie = new Movie { Title = title, OriginalTitle = title };
        if (tmdbId is not null)
        {
            movie.ExternalIds.Add(new ExternalServiceId { Provider = ExternalProvider.Tmdb, ExternalId = tmdbId });
        }

        return movie;
    }

    private static WatchProviderOffer Offer(
        string offerType,
        int providerId,
        string name = "Netflix",
        string? logoPath = "/logo.jpg",
        int displayPriority = 0)
        => new(offerType, providerId, name, logoPath, displayPriority);

    [Fact]
    public async Task GetStaleTargetsAsync_は未試行と期限切れのみを返し期限内を除外する()
    {
        await using var db = CreateContext();
        var notAttempted = CreateMovie("未試行", "1");
        var stale = CreateMovie("期限切れ", "2");
        var fresh = CreateMovie("期限内", "3");
        db.Movies.AddRange(notAttempted, stale, fresh);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var threshold = Now.AddDays(-30);
        db.MovieWatchProviderStates.AddRange(
            new MovieWatchProviderState { MovieId = stale.Id, AttemptedAt = threshold.AddDays(-1), FetchedAt = threshold.AddDays(-1) },
            new MovieWatchProviderState { MovieId = fresh.Id, AttemptedAt = Now, FetchedAt = Now });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieWatchProviderRepository(db);
        var targets = await repository.GetStaleTargetsAsync(threshold, 100, TestContext.Current.CancellationToken);

        targets.Select(t => t.MovieId).Should().BeEquivalentTo(new[] { notAttempted.Id, stale.Id });
    }

    [Fact]
    public async Task GetStaleTargetsAsync_はTMDBの外部IDを持たない映画を除外する()
    {
        await using var db = CreateContext();
        var withTmdb = CreateMovie("TMDBあり", "1");
        var withoutExternalId = CreateMovie("外部IDなし", null);
        var withEmptyExternalId = CreateMovie("空の外部ID", string.Empty);
        db.Movies.AddRange(withTmdb, withoutExternalId, withEmptyExternalId);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieWatchProviderRepository(db);
        var targets = await repository.GetStaleTargetsAsync(Now, 100, TestContext.Current.CancellationToken);

        targets.Should().ContainSingle();
        targets[0].MovieId.Should().Be(withTmdb.Id);
        targets[0].ExternalId.Should().Be("1");
    }

    [Fact]
    public async Task GetStaleTargetsAsync_は未試行を先頭に最終試行日時の昇順で返す()
    {
        await using var db = CreateContext();
        var older = CreateMovie("古い", "1");
        var newer = CreateMovie("新しい", "2");
        var notAttempted = CreateMovie("未試行", "3");
        db.Movies.AddRange(older, newer, notAttempted);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        db.MovieWatchProviderStates.AddRange(
            new MovieWatchProviderState { MovieId = older.Id, AttemptedAt = Now.AddDays(-60) },
            new MovieWatchProviderState { MovieId = newer.Id, AttemptedAt = Now.AddDays(-40) });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieWatchProviderRepository(db);
        var targets = await repository.GetStaleTargetsAsync(Now, 100, TestContext.Current.CancellationToken);

        targets.Select(t => t.MovieId).Should().Equal(notAttempted.Id, older.Id, newer.Id);
    }

    [Fact]
    public async Task GetStaleTargetsAsync_は件数上限を超えて返さない()
    {
        await using var db = CreateContext();
        db.Movies.AddRange(CreateMovie("A", "1"), CreateMovie("B", "2"), CreateMovie("C", "3"));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieWatchProviderRepository(db);
        var targets = await repository.GetStaleTargetsAsync(Now, 2, TestContext.Current.CancellationToken);

        targets.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetTargetAsync_はTMDBの外部IDがなければnullを返す()
    {
        await using var db = CreateContext();
        var withTmdb = CreateMovie("TMDBあり", "550");
        var without = CreateMovie("外部IDなし", null);
        db.Movies.AddRange(withTmdb, without);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieWatchProviderRepository(db);

        (await repository.GetTargetAsync(withTmdb.Id, TestContext.Current.CancellationToken))!.ExternalId.Should().Be("550");
        (await repository.GetTargetAsync(without.Id, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task ReplaceAsync_は全置換で古い行を残さず状態行も同時に更新する()
    {
        await using var db = CreateContext();
        var movie = CreateMovie("映画", "550");
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieWatchProviderRepository(db);
        await repository.ReplaceAsync(
            movie.Id,
            new[] { Offer("flatrate", 8, "Netflix"), Offer("flatrate", 84, "U-NEXT") },
            "https://example.com/watch",
            Now.AddDays(-1),
            TestContext.Current.CancellationToken);

        await repository.ReplaceAsync(
            movie.Id,
            new[] { Offer("rent", 10, "Amazon Video") },
            "https://example.com/watch2",
            Now,
            TestContext.Current.CancellationToken);

        await using var verifyDb = CreateContext();
        var rows = await verifyDb.MovieWatchProviders.Where(p => p.MovieId == movie.Id).ToListAsync(TestContext.Current.CancellationToken);
        rows.Should().ContainSingle();
        rows[0].OfferType.Should().Be("rent");

        var state = await verifyDb.MovieWatchProviderStates.SingleAsync(s => s.MovieId == movie.Id, TestContext.Current.CancellationToken);
        state.FetchedAt.Should().Be(Now);
        state.AttemptedAt.Should().Be(Now);
        state.WatchPageUrl.Should().Be("https://example.com/watch2");
    }

    [Fact]
    public async Task ReplaceAsync_は配信0件で行を空にし両日時を更新する()
    {
        await using var db = CreateContext();
        var movie = CreateMovie("映画", "550");
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieWatchProviderRepository(db);
        await repository.ReplaceAsync(movie.Id, new[] { Offer("flatrate", 8) }, null, Now.AddDays(-1), TestContext.Current.CancellationToken);
        await repository.ReplaceAsync(movie.Id, Array.Empty<WatchProviderOffer>(), null, Now, TestContext.Current.CancellationToken);

        await using var verifyDb = CreateContext();
        (await verifyDb.MovieWatchProviders.CountAsync(p => p.MovieId == movie.Id, TestContext.Current.CancellationToken)).Should().Be(0);
        var state = await verifyDb.MovieWatchProviderStates.SingleAsync(s => s.MovieId == movie.Id, TestContext.Current.CancellationToken);
        state.FetchedAt.Should().Be(Now);
    }

    [Fact]
    public async Task ReplaceAsync_は同じ提供形態とサービスの行を値の上書きで保持する()
    {
        await using var db = CreateContext();
        var movie = CreateMovie("映画", "550");
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieWatchProviderRepository(db);
        await repository.ReplaceAsync(movie.Id, new[] { Offer("flatrate", 8, "Netflix", "/old.jpg", 0) }, null, Now.AddDays(-1), TestContext.Current.CancellationToken);
        await repository.ReplaceAsync(movie.Id, new[] { Offer("flatrate", 8, "Netflix 改", "/new.jpg", 3) }, null, Now, TestContext.Current.CancellationToken);

        await using var verifyDb = CreateContext();
        var row = await verifyDb.MovieWatchProviders.SingleAsync(p => p.MovieId == movie.Id, TestContext.Current.CancellationToken);
        row.ProviderName.Should().Be("Netflix 改");
        row.LogoPath.Should().Be("/new.jpg");
        row.DisplayPriority.Should().Be(3);
    }

    [Fact]
    public async Task ReplaceAsync_は内容の異同を正しく返す()
    {
        await using var db = CreateContext();
        var movie = CreateMovie("映画", "550");
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieWatchProviderRepository(db);
        var first = await repository.ReplaceAsync(movie.Id, new[] { Offer("flatrate", 8) }, "https://example.com/watch", Now, TestContext.Current.CancellationToken);
        var same = await repository.ReplaceAsync(movie.Id, new[] { Offer("flatrate", 8) }, "https://example.com/watch", Now, TestContext.Current.CancellationToken);
        var urlChanged = await repository.ReplaceAsync(movie.Id, new[] { Offer("flatrate", 8) }, "https://example.com/other", Now, TestContext.Current.CancellationToken);
        var offersChanged = await repository.ReplaceAsync(movie.Id, new[] { Offer("flatrate", 8), Offer("rent", 10) }, "https://example.com/other", Now, TestContext.Current.CancellationToken);

        first.Should().BeTrue();
        same.Should().BeFalse();
        urlChanged.Should().BeTrue();
        offersChanged.Should().BeTrue();
    }

    [Fact]
    public async Task ReplaceAsync_は保存に失敗した場合に古い行を残す()
    {
        await using var db = CreateContext();
        var movie = CreateMovie("映画", "550");
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieWatchProviderRepository(db);
        await repository.ReplaceAsync(movie.Id, new[] { Offer("flatrate", 8, "Netflix") }, "https://example.com/watch", Now.AddDays(-1), TestContext.Current.CancellationToken);

        // 保存できない値（必須列が NULL）を含む置換は、削除も含めてトランザクションごとロールバックされる
        var act = async () => await repository.ReplaceAsync(
            movie.Id,
            new[] { Offer("rent", 10, name: null!) },
            "https://example.com/watch2",
            Now,
            TestContext.Current.CancellationToken);

        await act.Should().ThrowAsync<Exception>();

        await using var verifyDb = CreateContext();
        var rows = await verifyDb.MovieWatchProviders.Where(p => p.MovieId == movie.Id).ToListAsync(TestContext.Current.CancellationToken);
        rows.Should().ContainSingle();
        rows[0].OfferType.Should().Be("flatrate");
        var state = await verifyDb.MovieWatchProviderStates.SingleAsync(s => s.MovieId == movie.Id, TestContext.Current.CancellationToken);
        state.FetchedAt.Should().Be(Now.AddDays(-1));
    }

    [Fact]
    public async Task ReplaceAsync_は保存失敗後も同じコンテキストで次の置換を続行できる()
    {
        await using var db = CreateContext();
        var firstMovie = CreateMovie("映画1", "550");
        var secondMovie = CreateMovie("映画2", "551");
        db.Movies.AddRange(firstMovie, secondMovie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieWatchProviderRepository(db);
        var failed = async () => await repository.ReplaceAsync(
            firstMovie.Id,
            new[] { Offer("rent", 10, name: null!) },
            null,
            Now,
            TestContext.Current.CancellationToken);

        await failed.Should().ThrowAsync<DbUpdateException>();

        var changed = await repository.ReplaceAsync(
            secondMovie.Id,
            new[] { Offer("flatrate", 8, "Netflix") },
            null,
            Now,
            TestContext.Current.CancellationToken);

        changed.Should().BeTrue();

        await using var verifyDb = CreateContext();
        var rows = await verifyDb.MovieWatchProviders
            .Where(p => p.MovieId == secondMovie.Id)
            .ToListAsync(TestContext.Current.CancellationToken);
        rows.Should().ContainSingle();
        rows[0].ProviderName.Should().Be("Netflix");
    }

    [Fact]
    public async Task MarkAttemptedAsync_は状態行がなければ最終取得日時をnullで作成する()
    {
        await using var db = CreateContext();
        var movie = CreateMovie("映画", "550");
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieWatchProviderRepository(db);
        await repository.MarkAttemptedAsync(movie.Id, Now, TestContext.Current.CancellationToken);

        await using var verifyDb = CreateContext();
        var state = await verifyDb.MovieWatchProviderStates.SingleAsync(s => s.MovieId == movie.Id, TestContext.Current.CancellationToken);
        state.FetchedAt.Should().BeNull();
        state.AttemptedAt.Should().Be(Now);
    }

    [Fact]
    public async Task MarkAttemptedAsync_は既存の配信情報と最終取得日時を保持する()
    {
        await using var db = CreateContext();
        var movie = CreateMovie("映画", "550");
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieWatchProviderRepository(db);
        await repository.ReplaceAsync(movie.Id, new[] { Offer("flatrate", 8) }, "https://example.com/watch", Now.AddDays(-40), TestContext.Current.CancellationToken);
        await repository.MarkAttemptedAsync(movie.Id, Now, TestContext.Current.CancellationToken);

        await using var verifyDb = CreateContext();
        (await verifyDb.MovieWatchProviders.CountAsync(p => p.MovieId == movie.Id, TestContext.Current.CancellationToken)).Should().Be(1);
        var state = await verifyDb.MovieWatchProviderStates.SingleAsync(s => s.MovieId == movie.Id, TestContext.Current.CancellationToken);
        state.FetchedAt.Should().Be(Now.AddDays(-40));
        state.AttemptedAt.Should().Be(Now);
        state.WatchPageUrl.Should().Be("https://example.com/watch");
    }

    [Fact]
    public async Task ReplaceAsync_は映画の更新日時を変更しない()
    {
        await using var db = CreateContext();
        var movie = CreateMovie("映画", "550");
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var originalUpdatedAt = movie.UpdatedAt;

        var repository = new MovieWatchProviderRepository(db);
        await repository.ReplaceAsync(movie.Id, new[] { Offer("flatrate", 8) }, null, Now, TestContext.Current.CancellationToken);

        await using var verifyDb = CreateContext();
        var stored = await verifyDb.Movies.SingleAsync(m => m.Id == movie.Id, TestContext.Current.CancellationToken);
        stored.UpdatedAt.Should().Be(originalUpdatedAt);
    }

    [Fact]
    public async Task ReplaceAsync_は別々のコンテキストからの連続実行でもデータが壊れない()
    {
        await using var seedDb = CreateContext();
        var movie = CreateMovie("映画", "550");
        seedDb.Movies.Add(movie);
        await seedDb.SaveChangesAsync(TestContext.Current.CancellationToken);

        await using (var db1 = CreateContext())
        {
            await new MovieWatchProviderRepository(db1).ReplaceAsync(
                movie.Id, new[] { Offer("flatrate", 8, "Netflix") }, null, Now.AddMinutes(-1), TestContext.Current.CancellationToken);
        }

        await using (var db2 = CreateContext())
        {
            await new MovieWatchProviderRepository(db2).ReplaceAsync(
                movie.Id, new[] { Offer("flatrate", 8, "Netflix"), Offer("rent", 10, "Amazon Video") }, null, Now, TestContext.Current.CancellationToken);
        }

        await using var verifyDb = CreateContext();
        var rows = await verifyDb.MovieWatchProviders.Where(p => p.MovieId == movie.Id).ToListAsync(TestContext.Current.CancellationToken);
        rows.Should().HaveCount(2);
        (await verifyDb.MovieWatchProviderStates.CountAsync(s => s.MovieId == movie.Id, TestContext.Current.CancellationToken)).Should().Be(1);
    }
}
