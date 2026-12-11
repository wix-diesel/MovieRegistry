using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.Enums;

namespace MovieCollector.Tests.Repositories;

public class MovieReviewScoreRepositoryTests
{
    private static readonly DateTime Now = new(2026, 8, 15, 0, 0, 0, DateTimeKind.Utc);

    private static DbContextOptions<MovieDbContext> CreateOptions()
        => new DbContextOptionsBuilder<MovieDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;

    private static MovieDbContext CreateContext(DbContextOptions<MovieDbContext> options)
        => new(options);

    private static Movie CreateMovie(string title, ExternalProvider? provider, string externalId)
    {
        var movie = new Movie { Title = title, OriginalTitle = title };
        if (provider is not null)
        {
            movie.ExternalIds.Add(new ExternalServiceId { Provider = provider.Value, ExternalId = externalId });
        }
        return movie;
    }

    [Fact]
    public async Task GetStaleTargetsAsync_は未取得と期限切れのみを返し期限内を除外する()
    {
        await using var db = CreateContext(CreateOptions());
        var notFetched = CreateMovie("未取得", ExternalProvider.Tmdb, "1");
        var stale = CreateMovie("期限切れ", ExternalProvider.Tmdb, "2");
        var fresh = CreateMovie("期限内", ExternalProvider.Tmdb, "3");
        db.Movies.AddRange(notFetched, stale, fresh);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var threshold = Now.AddDays(-7);
        db.MovieReviewScores.AddRange(
            new MovieReviewScore { MovieId = stale.Id, Provider = ExternalProvider.Tmdb, Score = 7m, VoteCount = 10, FetchedAt = threshold.AddDays(-1) },
            new MovieReviewScore { MovieId = fresh.Id, Provider = ExternalProvider.Tmdb, Score = 8m, VoteCount = 20, FetchedAt = Now });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieReviewScoreRepository(db);
        var targets = await repository.GetStaleTargetsAsync(ExternalProvider.Tmdb, threshold, 100, TestContext.Current.CancellationToken);

        targets.Select(t => t.MovieId).Should().BeEquivalentTo(new[] { notFetched.Id, stale.Id });
    }

    [Fact]
    public async Task GetStaleTargetsAsync_は対象提供元の外部IDを持たない映画を除外する()
    {
        await using var db = CreateContext(CreateOptions());
        var withTmdb = CreateMovie("TMDBあり", ExternalProvider.Tmdb, "1");
        var withImdbOnly = CreateMovie("IMDbのみ", ExternalProvider.Imdb, "tt0001");
        var withoutExternalId = CreateMovie("外部IDなし", null, string.Empty);
        db.Movies.AddRange(withTmdb, withImdbOnly, withoutExternalId);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieReviewScoreRepository(db);
        var targets = await repository.GetStaleTargetsAsync(ExternalProvider.Tmdb, Now, 100, TestContext.Current.CancellationToken);

        targets.Should().ContainSingle();
        targets[0].MovieId.Should().Be(withTmdb.Id);
        targets[0].ExternalId.Should().Be("1");
    }

    [Fact]
    public async Task GetStaleTargetsAsync_は未取得を先頭に最終取得日時の昇順で返す()
    {
        await using var db = CreateContext(CreateOptions());
        var older = CreateMovie("古い", ExternalProvider.Tmdb, "1");
        var newer = CreateMovie("新しい", ExternalProvider.Tmdb, "2");
        var notFetched = CreateMovie("未取得", ExternalProvider.Tmdb, "3");
        db.Movies.AddRange(older, newer, notFetched);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var threshold = Now;
        db.MovieReviewScores.AddRange(
            new MovieReviewScore { MovieId = older.Id, Provider = ExternalProvider.Tmdb, Score = 7m, VoteCount = 10, FetchedAt = Now.AddDays(-30) },
            new MovieReviewScore { MovieId = newer.Id, Provider = ExternalProvider.Tmdb, Score = 8m, VoteCount = 20, FetchedAt = Now.AddDays(-10) });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieReviewScoreRepository(db);
        var targets = await repository.GetStaleTargetsAsync(ExternalProvider.Tmdb, threshold, 100, TestContext.Current.CancellationToken);

        targets.Select(t => t.MovieId).Should().Equal(notFetched.Id, older.Id, newer.Id);
    }

    [Fact]
    public async Task GetStaleTargetsAsync_は指定した件数で打ち切る()
    {
        await using var db = CreateContext(CreateOptions());
        for (var i = 1; i <= 5; i++)
        {
            db.Movies.Add(CreateMovie($"映画{i}", ExternalProvider.Tmdb, i.ToString()));
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieReviewScoreRepository(db);
        var targets = await repository.GetStaleTargetsAsync(ExternalProvider.Tmdb, Now, 2, TestContext.Current.CancellationToken);

        targets.Should().HaveCount(2);
    }

    [Fact]
    public async Task GetStaleTargetsAsync_は別提供元のスコア行を期限判定に使わない()
    {
        await using var db = CreateContext(CreateOptions());
        var movie = CreateMovie("映画", ExternalProvider.Tmdb, "1");
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        // IMDb のスコアは取得済みだが TMDB は未取得なので、対象に残る
        db.MovieReviewScores.Add(new MovieReviewScore
        {
            MovieId = movie.Id,
            Provider = ExternalProvider.Imdb,
            Score = 9m,
            VoteCount = 100,
            FetchedAt = Now
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieReviewScoreRepository(db);
        var targets = await repository.GetStaleTargetsAsync(ExternalProvider.Tmdb, Now.AddDays(-7), 100, TestContext.Current.CancellationToken);

        targets.Should().ContainSingle();
        targets[0].MovieId.Should().Be(movie.Id);
    }

    [Fact]
    public async Task UpsertAsync_は行がない場合に追加して変化ありを返す()
    {
        await using var db = CreateContext(CreateOptions());
        var movie = CreateMovie("映画", ExternalProvider.Tmdb, "1");
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieReviewScoreRepository(db);
        var changed = await repository.UpsertAsync(movie.Id, ExternalProvider.Tmdb, 8.44m, 30234, Now, TestContext.Current.CancellationToken);

        changed.Should().BeTrue();
        var saved = await db.MovieReviewScores.SingleAsync(TestContext.Current.CancellationToken);
        saved.Score.Should().Be(8.44m);
        saved.VoteCount.Should().Be(30234);
        saved.FetchedAt.Should().Be(Now);
    }

    [Fact]
    public async Task UpsertAsync_は値が変化した場合に更新して変化ありを返す()
    {
        await using var db = CreateContext(CreateOptions());
        var movie = CreateMovie("映画", ExternalProvider.Tmdb, "1");
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.MovieReviewScores.Add(new MovieReviewScore
        {
            MovieId = movie.Id,
            Provider = ExternalProvider.Tmdb,
            Score = 8.00m,
            VoteCount = 100,
            FetchedAt = Now.AddDays(-30)
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieReviewScoreRepository(db);
        var changed = await repository.UpsertAsync(movie.Id, ExternalProvider.Tmdb, 8.50m, 120, Now, TestContext.Current.CancellationToken);

        changed.Should().BeTrue();
        var saved = await db.MovieReviewScores.SingleAsync(TestContext.Current.CancellationToken);
        saved.Score.Should().Be(8.50m);
        saved.VoteCount.Should().Be(120);
        saved.FetchedAt.Should().Be(Now);
    }

    [Fact]
    public async Task UpsertAsync_は値が同じ場合に取得日時のみ更新して変化なしを返す()
    {
        await using var db = CreateContext(CreateOptions());
        var movie = CreateMovie("映画", ExternalProvider.Tmdb, "1");
        db.Movies.Add(movie);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.MovieReviewScores.Add(new MovieReviewScore
        {
            MovieId = movie.Id,
            Provider = ExternalProvider.Tmdb,
            Score = 8.00m,
            VoteCount = 100,
            FetchedAt = Now.AddDays(-30)
        });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var repository = new MovieReviewScoreRepository(db);
        var changed = await repository.UpsertAsync(movie.Id, ExternalProvider.Tmdb, 8.00m, 100, Now, TestContext.Current.CancellationToken);

        changed.Should().BeFalse();
        var saved = await db.MovieReviewScores.SingleAsync(TestContext.Current.CancellationToken);
        saved.FetchedAt.Should().Be(Now);
    }

    [Fact]
    public async Task UpsertAsync_は同一映画へ並行に呼ばれても行が重複しない()
    {
        var options = CreateOptions();
        long movieId;
        await using (var seed = CreateContext(options))
        {
            var movie = CreateMovie("映画", ExternalProvider.Tmdb, "1");
            seed.Movies.Add(movie);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
            movieId = movie.Id;
        }

        // 別々の DbContext（＝別レプリカ相当）から同じ行を Upsert する
        await using var db1 = CreateContext(options);
        await using var db2 = CreateContext(options);
        var repository1 = new MovieReviewScoreRepository(db1);
        var repository2 = new MovieReviewScoreRepository(db2);

        await repository1.UpsertAsync(movieId, ExternalProvider.Tmdb, 8.00m, 100, Now.AddMinutes(-1), TestContext.Current.CancellationToken);
        await repository2.UpsertAsync(movieId, ExternalProvider.Tmdb, 8.50m, 120, Now, TestContext.Current.CancellationToken);

        await using var verify = CreateContext(options);
        var rows = await verify.MovieReviewScores.Where(s => s.MovieId == movieId).ToListAsync(TestContext.Current.CancellationToken);
        rows.Should().ContainSingle();
        rows[0].Score.Should().Be(8.50m);
        rows[0].VoteCount.Should().Be(120);
    }
}
