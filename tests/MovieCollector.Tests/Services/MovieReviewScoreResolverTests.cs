using FluentAssertions;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieCollector.Tests.Services;

public class MovieReviewScoreResolverTests
{
    private static Movie CreateMovie(params MovieReviewScore[] scores) =>
        new() { Id = 1, ExternalReviewScores = scores.ToList() };

    private static MovieReviewScore CreateScore(ExternalProvider provider, decimal score, int voteCount) =>
        new()
        {
            MovieId = 1,
            Provider = provider,
            Score = score,
            VoteCount = voteCount,
            FetchedAt = DateTime.UtcNow
        };

    [Theory]
    [InlineData(ExternalProvider.Tmdb)]
    [InlineData(ExternalProvider.Imdb)]
    public void Resolve_ReturnsNulls_WhenNoScoreRow(ExternalProvider provider)
    {
        // Arrange
        var movie = CreateMovie();

        // Act
        var (score, voteCount) = MovieReviewScoreResolver.Resolve(movie, provider);

        // Assert
        score.Should().BeNull();
        voteCount.Should().BeNull();
    }

    [Theory]
    [InlineData(ExternalProvider.Tmdb)]
    [InlineData(ExternalProvider.Imdb)]
    public void Resolve_ReturnsNulls_WhenVoteCountIsZero(ExternalProvider provider)
    {
        // Arrange: 投票数 0 は「評価なし」として扱う
        var movie = CreateMovie(CreateScore(provider, 0m, 0));

        // Act
        var (score, voteCount) = MovieReviewScoreResolver.Resolve(movie, provider);

        // Assert
        score.Should().BeNull();
        voteCount.Should().BeNull();
    }

    [Fact]
    public void Resolve_ReturnsStoredValues_WhenScoreExists()
    {
        // Arrange
        var movie = CreateMovie(CreateScore(ExternalProvider.Tmdb, 8.44m, 30234));

        // Act
        var (score, voteCount) = MovieReviewScoreResolver.Resolve(movie, ExternalProvider.Tmdb);

        // Assert
        score.Should().Be(8.44m);
        voteCount.Should().Be(30234);
    }

    [Fact]
    public void Resolve_ReturnsNulls_WhenOnlyOtherProviderExists()
    {
        // Arrange: 別提供元（IMDb）の行は TMDB スコアとして扱わない
        var movie = CreateMovie(CreateScore(ExternalProvider.Imdb, 9.10m, 1000));

        // Act
        var (score, voteCount) = MovieReviewScoreResolver.Resolve(movie, ExternalProvider.Tmdb);

        // Assert
        score.Should().BeNull();
        voteCount.Should().BeNull();
    }

    [Fact]
    public void Resolve_ReturnsEachProviderScore_WhenBothProvidersExist()
    {
        // Arrange: TMDB と IMDb の両方の行がある場合、提供元ごとに正しい値を返す
        var movie = CreateMovie(
            CreateScore(ExternalProvider.Tmdb, 8.44m, 30234),
            CreateScore(ExternalProvider.Imdb, 9.30m, 2845123));

        // Act
        var tmdb = MovieReviewScoreResolver.Resolve(movie, ExternalProvider.Tmdb);
        var imdb = MovieReviewScoreResolver.Resolve(movie, ExternalProvider.Imdb);

        // Assert
        tmdb.Should().Be((8.44m, 30234));
        imdb.Should().Be((9.30m, 2845123));
    }
}
