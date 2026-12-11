using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Repositories;

/// <summary>一覧とタイトル検索の絞り込み、評価順、ページ境界を検証する。</summary>
public class MovieRepositoryPagingTests
{
    /// <summary>本人の条件と入口固有の条件を満たす映画を、同点は ID 順、未評価は末尾で返す。</summary>
    [Theory]
    [InlineData(false, "asc")]
    [InlineData(false, "desc")]
    [InlineData(true, "asc")]
    [InlineData(true, "desc")]
    public async Task PagesFilteredMoviesByCurrentUserRating(bool search, string direction)
    {
        await using var db = new MovieDbContext(new DbContextOptionsBuilder<MovieDbContext>()
            .UseSqlite("Data Source=:memory:").Options);
        var cancellationToken = TestContext.Current.CancellationToken;
        await db.Database.OpenConnectionAsync(cancellationToken);
        await db.Database.EnsureCreatedAsync(cancellationToken);

        var user = Guid.NewGuid();
        var other = Guid.NewGuid();
        var genre = new Genre { Name = "ドラマ" };
        var series = new Series { Name = "シリーズ" };
        var tag = new Tag { Name = "おすすめ" };
        // 1〜4 は共通の対象。5〜7 は所有・Wishlist・タグのいずれかが対象外。
        // 8・9 は検索のみ、10 は一覧のみでヒットする。
        for (var id = 1; id <= 10; id++)
        {
            var movie = new Movie { Id = id, Title = "夜", OriginalTitle = id == 10 ? "Day" : "Night" };
            if (id != 7) movie.Tags.Add(tag);
            if (id != 8) movie.Genres.Add(genre);
            if (id != 9) movie.Series.Add(series);
            db.Movies.Add(movie);
            db.UserMovieOwnerships.Add(new() { Movie = movie, UserId = id == 5 ? other : user });
            db.UserMovieWishlists.Add(new() { Movie = movie, UserId = id == 6 ? other : user });
        }
        db.UserMovieReviews.AddRange(
            new UserMovieReview { MovieId = 1, UserId = other, Rating = 10 },
            new UserMovieReview { MovieId = 2, UserId = user, Rating = 6 },
            new UserMovieReview { MovieId = 3, UserId = user, Rating = 6 },
            new UserMovieReview { MovieId = 4, UserId = user, Rating = 9 });
        await db.SaveChangesAsync(cancellationToken);
        db.ChangeTracker.Clear();

        var repository = new MovieRepository(NullLogger<MovieRepository>.Instance, db);
        long[] rated = direction == "desc" ? [4, 2, 3] : [2, 3, 4];
        long[] expected = search ? [.. rated, 1, 8, 9] : [.. rated, 1, 10];
        const int pageSize = 2;
        for (var skip = 0; skip < expected.Length + pageSize; skip += pageSize)
        {
            var page = search
                ? await repository.SearchMoviesByTitleAsync("夜 Night", skip, pageSize, "reviewScore", direction,
                    user, ownedOnly: true, wishlistOnly: true, tagId: tag.Id)
                : await repository.GetMoviesAsync(skip, pageSize, "reviewScore", direction, genre.Id, series.Id,
                    user, ownedOnly: true, wishlistOnly: true, tagId: tag.Id);

            page.TotalCount.Should().Be(expected.Length);
            page.Items.Select(m => m.Id).Should().Equal(expected.Skip(skip).Take(pageSize));
        }
    }
}
