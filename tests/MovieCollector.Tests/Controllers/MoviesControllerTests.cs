using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using MovieRegistry.Catalog.API.Application.Common;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Controllers;
using DotNext;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using System.Security.Claims;

namespace MovieCollector.Tests.Controllers;

public class MoviesControllerTests
{
    private static readonly Guid TestUserId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private readonly Mock<IMovieService> _mockMovieService;
    private readonly Mock<ILogger<MoviesController>> _mockLogger;
    private readonly MoviesController _controller;

    public MoviesControllerTests()
    {
        _mockMovieService = new Mock<IMovieService>();
        _mockLogger = new Mock<ILogger<MoviesController>>();
        _controller = CreateController();
    }

    #region SearchMoviesAsync - 一覧取得 Tests

    [Fact]
    public async Task SearchMoviesAsync_WithNoQuery_WhenSuccessful_ReturnsOkWithMovies()
    {
        // Arrange
        var expectedMoviesList = new MoviesList
        {
            Page = 1,
            TotalPage = 1,
            TotalResults = 2,
            Results = new List<MovieSummaryDto>
            {
                new() { Id = 1, Title = "Test Movie 1" },
                new() { Id = 2, Title = "Test Movie 2" }
            }
        };
        var result = new Result<MoviesList>(expectedMoviesList);
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchMoviesAsync(null);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedMoviesList);
    }

    [Fact]
    public async Task SearchMoviesAsync_はTMDBスコアをresultsに含める()
    {
        // Arrange
        var expectedMoviesList = new MoviesList
        {
            Page = 1,
            TotalPage = 1,
            TotalResults = 1,
            Results = new List<MovieSummaryDto>
            {
                new() { Id = 1, Title = "Test Movie 1", TmdbReviewScore = 8.5m }
            }
        };
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(new Result<MoviesList>(expectedMoviesList));

        // Act
        var actionResult = await _controller.SearchMoviesAsync(null);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var moviesList = okResult.Value.Should().BeOfType<MoviesList>().Subject;
        moviesList.Results.Single().TmdbReviewScore.Should().Be(8.5m);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithNoQuery_WithCustomPagination_CallsServiceWithCorrectParameters()
    {
        // Arrange
        var skip = 10;
        var take = 25;
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(skip, take, null, null, null, null, TestUserId))
            .ReturnsAsync(result);

        // Act
        await _controller.SearchMoviesAsync(null, skip, take);

        // Assert
        _mockMovieService.Verify(s => s.GetMoviesAsync(skip, take, null, null, null, null, TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithNoQuery_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var exception = new Exception("Database error");
        var result = new Result<MoviesList>(exception);
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchMoviesAsync(null);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region SearchMoviesAsync - ソート・フィルタ Tests

    [Fact]
    public async Task SearchMoviesAsync_WithNoQuery_WithSortByTitle_CallsServiceWithCorrectParameters()
    {
        // Arrange
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(0, 50, "title", "asc", null, null, TestUserId))
            .ReturnsAsync(result);

        // Act
        await _controller.SearchMoviesAsync(null, sortBy: "title", sortOrder: "asc");

        // Assert
        _mockMovieService.Verify(s => s.GetMoviesAsync(0, 50, "title", "asc", null, null, TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithNoQuery_WithSortByReleasedDate_CallsServiceWithCorrectParameters()
    {
        // Arrange
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(0, 50, "releasedDate", "desc", null, null, TestUserId))
            .ReturnsAsync(result);

        // Act
        await _controller.SearchMoviesAsync(null, sortBy: "releasedDate", sortOrder: "desc");

        // Assert
        _mockMovieService.Verify(s => s.GetMoviesAsync(0, 50, "releasedDate", "desc", null, null, TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithNoQuery_WithGenreFilter_CallsServiceWithCorrectParameters()
    {
        // Arrange
        var genreId = 5;
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(0, 50, null, null, genreId, null, TestUserId))
            .ReturnsAsync(result);

        // Act
        await _controller.SearchMoviesAsync(null, genreId: genreId);

        // Assert
        _mockMovieService.Verify(s => s.GetMoviesAsync(0, 50, null, null, genreId, null, TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithNoQuery_WithAllParameters_CallsServiceWithCorrectParameters()
    {
        // Arrange
        var skip = 10;
        var take = 20;
        var sortBy = "title";
        var sortOrder = "desc";
        var genreId = 3;
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(skip, take, sortBy, sortOrder, genreId, null, TestUserId))
            .ReturnsAsync(result);

        // Act
        await _controller.SearchMoviesAsync(null, skip, take, sortBy, sortOrder, genreId);

        // Assert
        _mockMovieService.Verify(s => s.GetMoviesAsync(skip, take, sortBy, sortOrder, genreId, null, TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithNoQuery_WithSeriesFilter_CallsServiceWithCorrectParameters()
    {
        // Arrange
        var seriesId = 3;
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(0, 50, null, null, null, seriesId, TestUserId))
            .ReturnsAsync(result);

        // Act
        await _controller.SearchMoviesAsync(null, seriesId: seriesId);

        // Assert
        _mockMovieService.Verify(s => s.GetMoviesAsync(0, 50, null, null, null, seriesId, TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithNoQuery_WithTagFilter_CallsServiceWithCorrectParameters()
    {
        // Arrange
        var tagId = 7L;
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(0, 50, null, null, null, null, TestUserId, false, false, tagId))
            .ReturnsAsync(result);

        // Act
        await _controller.SearchMoviesAsync(null, tagId: tagId);

        // Assert
        _mockMovieService.Verify(s => s.GetMoviesAsync(0, 50, null, null, null, null, TestUserId, false, false, tagId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithQuery_WithTagFilter_PassesTagIdToTitleSearch()
    {
        // Arrange
        var tagId = 7L;
        var query = "Matrix";
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.SearchMoviesByTitleAsync(query, 0, 50, null, null, TestUserId, false, false, tagId))
            .ReturnsAsync(result);

        // Act
        await _controller.SearchMoviesAsync(query, tagId: tagId);

        // Assert
        _mockMovieService.Verify(s => s.SearchMoviesByTitleAsync(query, 0, 50, null, null, TestUserId, false, false, tagId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithNonPositiveTagId_ReturnsBadRequest()
    {
        // Act
        var actionResult = await _controller.SearchMoviesAsync(null, tagId: 0);

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    #endregion

    #region GetMovieAsync Tests

    [Fact]
    public async Task GetMovieAsync_WhenMovieExists_ReturnsOkWithMovie()
    {
        // Arrange
        var movieId = 1L;
        var expectedMovie = new MovieDetailDto { Id = movieId, Title = "Test Movie" };
        var result = new Result<MovieDetailDto>(expectedMovie);
        _mockMovieService
            .Setup(s => s.GetMovieByIdAsync(movieId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetMovieAsync(movieId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedMovie);
    }

    [Fact]
    public async Task GetMovieAsync_はTMDBスコアと投票数をレスポンスに含める()
    {
        // Arrange
        var movieId = 1L;
        var expectedMovie = new MovieDetailDto
        {
            Id = movieId,
            Title = "Test Movie",
            TmdbReviewScore = 8.44m,
            TmdbVoteCount = 30234
        };
        _mockMovieService
            .Setup(s => s.GetMovieByIdAsync(movieId))
            .ReturnsAsync(new Result<MovieDetailDto>(expectedMovie));

        // Act
        var actionResult = await _controller.GetMovieAsync(movieId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var dto = okResult.Value.Should().BeOfType<MovieDetailDto>().Subject;
        dto.TmdbReviewScore.Should().Be(8.44m);
        dto.TmdbVoteCount.Should().Be(30234);
    }

    [Fact]
    public async Task GetMovieAsync_はIMDbスコアと投票数をレスポンスに含める()
    {
        // Arrange
        var movieId = 1L;
        var expectedMovie = new MovieDetailDto
        {
            Id = movieId,
            Title = "Test Movie",
            ImdbReviewScore = 9.30m,
            ImdbVoteCount = 2845123
        };
        _mockMovieService
            .Setup(s => s.GetMovieByIdAsync(movieId))
            .ReturnsAsync(new Result<MovieDetailDto>(expectedMovie));

        // Act
        var actionResult = await _controller.GetMovieAsync(movieId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var dto = okResult.Value.Should().BeOfType<MovieDetailDto>().Subject;
        dto.ImdbReviewScore.Should().Be(9.30m);
        dto.ImdbVoteCount.Should().Be(2845123);
    }

    [Fact]
    public async Task GetMovieAsync_は配信情報と視聴ページURLをレスポンスに含める()
    {
        // Arrange
        var movieId = 1L;
        var expectedMovie = new MovieDetailDto
        {
            Id = movieId,
            Title = "Test Movie",
            WatchPageUrl = "https://www.themoviedb.org/movie/550/watch?locale=JP",
            WatchProviders = new List<MovieWatchProviderGroupDto>
            {
                new()
                {
                    OfferType = "flatrate",
                    Label = "定額見放題",
                    Providers = new List<MovieWatchProviderDto>
                    {
                        new() { ProviderId = 8, Name = "Netflix", LogoUrl = "https://image.tmdb.org/t/p/original/logo.jpg" },
                    }
                }
            }
        };
        _mockMovieService
            .Setup(s => s.GetMovieByIdAsync(movieId))
            .ReturnsAsync(new Result<MovieDetailDto>(expectedMovie));

        // Act
        var actionResult = await _controller.GetMovieAsync(movieId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var dto = okResult.Value.Should().BeOfType<MovieDetailDto>().Subject;
        dto.WatchProviders.Should().ContainSingle();
        dto.WatchProviders[0].OfferType.Should().Be("flatrate");
        dto.WatchProviders[0].Label.Should().Be("定額見放題");
        dto.WatchProviders[0].Providers[0].Name.Should().Be("Netflix");
        dto.WatchPageUrl.Should().Be("https://www.themoviedb.org/movie/550/watch?locale=JP");
    }

    [Fact]
    public async Task GetMovieAsync_は配信情報が未取得でも200で既存フィールドを返す()
    {
        // Arrange: 未取得でも watchProviders は空配列・watchPageUrl は null になり、他のフィールドは通常どおり返る
        var movieId = 1L;
        var expectedMovie = new MovieDetailDto
        {
            Id = movieId,
            Title = "Test Movie",
            TmdbReviewScore = 8.44m,
        };
        _mockMovieService
            .Setup(s => s.GetMovieByIdAsync(movieId))
            .ReturnsAsync(new Result<MovieDetailDto>(expectedMovie));

        // Act
        var actionResult = await _controller.GetMovieAsync(movieId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.StatusCode.Should().Be(StatusCodes.Status200OK);
        var dto = okResult.Value.Should().BeOfType<MovieDetailDto>().Subject;
        dto.WatchProviders.Should().BeEmpty();
        dto.WatchPageUrl.Should().BeNull();
        dto.Title.Should().Be("Test Movie");
        dto.TmdbReviewScore.Should().Be(8.44m);
    }

    [Fact]
    public async Task GetMovieAsync_WhenMovieNotFound_ReturnsNotFound()
    {
        // Arrange
        var movieId = 999L;
        var result = new Result<MovieDetailDto>(new KeyNotFoundException());
        _mockMovieService
            .Setup(s => s.GetMovieByIdAsync(movieId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetMovieAsync(movieId);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {movieId} is not found.");
    }

    [Fact]
    public async Task GetMovieAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var movieId = 1L;
        var exception = new Exception("Database error");
        var result = new Result<MovieDetailDto>(exception);
        _mockMovieService
            .Setup(s => s.GetMovieByIdAsync(movieId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetMovieAsync(movieId);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region CreateMovieAsync Tests

    [Fact]
    public async Task CreateMovieAsync_WhenSuccessful_ReturnsOkWithCreatedMovie()
    {
        // Arrange
        var createDto = new MovieCreateDto { Title = "New Movie" };
        var createdMovie = new MovieDetailDto { Id = 1, Title = "New Movie" };
        var result = new Result<MovieDetailDto>(createdMovie);
        _mockMovieService
            .Setup(s => s.AddMovieAsync(createDto))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.CreateMovieAsync(createDto);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(createdMovie);
    }

    [Fact]
    public async Task CreateMovieAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var createDto = new MovieCreateDto { Title = "New Movie" };
        var exception = new Exception("Validation error");
        var result = new Result<MovieDetailDto>(exception);
        _mockMovieService
            .Setup(s => s.AddMovieAsync(createDto))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.CreateMovieAsync(createDto);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region UpdateMovieAsync Tests

    [Fact]
    public async Task UpdateMovieAsync_WhenSuccessful_ReturnsOkWithUpdatedMovie()
    {
        // Arrange
        var movieId = 1L;
        var updateDto = new MovieUpdateDto { Title = "Updated Movie" };
        var updatedMovie = new MovieDetailDto { Id = movieId, Title = "Updated Movie" };
        var result = new Result<MovieDetailDto>(updatedMovie);
        _mockMovieService
            .Setup(s => s.UpdateMovieAsync(It.Is<MovieUpdateDto>(d => d.Id == (int)movieId)))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.UpdateMovieAsync(movieId, updateDto);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(updatedMovie);
        updateDto.Id.Should().Be((int)movieId);
    }

    [Fact]
    public async Task UpdateMovieAsync_WhenMovieNotFound_ReturnsNotFound()
    {
        // Arrange
        var movieId = 999L;
        var updateDto = new MovieUpdateDto { Title = "Updated Movie" };
        var result = new Result<MovieDetailDto>(new KeyNotFoundException());
        _mockMovieService
            .Setup(s => s.UpdateMovieAsync(It.IsAny<MovieUpdateDto>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.UpdateMovieAsync(movieId, updateDto);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {movieId} is not found.");
    }

    [Fact]
    public async Task UpdateMovieAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var movieId = 1L;
        var updateDto = new MovieUpdateDto { Title = "Updated Movie" };
        var exception = new Exception("Database error");
        var result = new Result<MovieDetailDto>(exception);
        _mockMovieService
            .Setup(s => s.UpdateMovieAsync(It.IsAny<MovieUpdateDto>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.UpdateMovieAsync(movieId, updateDto);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region DeleteAsync Tests

    [Fact]
    public async Task DeleteAsync_WhenSuccessful_ReturnsNoContent()
    {
        // Arrange
        var movieId = 1L;
        var result = new Result<bool>(true);
        _mockMovieService
            .Setup(s => s.DeleteMovieAsync(movieId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.DeleteAsync(movieId);

        // Assert
        actionResult.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task DeleteAsync_WhenMovieNotFound_ReturnsNotFound()
    {
        // Arrange
        var movieId = 999L;
        var result = new Result<bool>(new KeyNotFoundException());
        _mockMovieService
            .Setup(s => s.DeleteMovieAsync(movieId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.DeleteAsync(movieId);

        // Assert
        var notFoundResult = actionResult.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {movieId} is not found.");
    }

    [Fact]
    public async Task DeleteAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var movieId = 1L;
        var exception = new Exception("Database error");
        var result = new Result<bool>(exception);
        _mockMovieService
            .Setup(s => s.DeleteMovieAsync(movieId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.DeleteAsync(movieId);

        // Assert
        var badRequestResult = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region SearchMoviesAsync - 検索 Tests

    [Fact]
    public async Task SearchMoviesAsync_WhenSuccessful_ReturnsOkWithMovies()
    {
        // Arrange
        var query = "Matrix";
        var expectedMoviesList = new MoviesList
        {
            Page = 1,
            TotalPage = 1,
            TotalResults = 2,
            Results = new List<MovieSummaryDto>
            {
                new() { Id = 1, Title = "The Matrix", OriginalTitle = "The Matrix" },
                new() { Id = 2, Title = "マトリックス リローデッド", OriginalTitle = "The Matrix Reloaded" }
            }
        };
        var result = new Result<MoviesList>(expectedMoviesList);
        _mockMovieService
            .Setup(s => s.SearchMoviesByTitleAsync(query, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchMoviesAsync(query);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedMoviesList);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithPagination_CallsServiceWithCorrectParameters()
    {
        // Arrange
        var query = "Matrix";
        var skip = 10;
        var take = 20;
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.SearchMoviesByTitleAsync(query, skip, take, null, null, TestUserId))
            .ReturnsAsync(result);

        // Act
        await _controller.SearchMoviesAsync(query, skip, take);

        // Assert
        _mockMovieService.Verify(s => s.SearchMoviesByTitleAsync(query, skip, take, null, null, TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithEmptyQuery_CallsGetMoviesService()
    {
        // Arrange
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchMoviesAsync("");

        // Assert
        _mockMovieService.Verify(s => s.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<Guid?>()), Times.Once);
        actionResult.Result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task SearchMoviesAsync_WithNullQuery_CallsGetMoviesService()
    {
        // Arrange
        string? query = null;
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchMoviesAsync(query);

        // Assert
        _mockMovieService.Verify(s => s.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<Guid?>()), Times.Once);
        actionResult.Result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task SearchMoviesAsync_WithWhitespaceQuery_CallsGetMoviesService()
    {
        // Arrange
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchMoviesAsync("   ");

        // Assert
        _mockMovieService.Verify(s => s.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<Guid?>()), Times.Once);
        actionResult.Result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task SearchMoviesAsync_WhenNoMoviesFound_ReturnsOkWithEmptyList()
    {
        // Arrange
        var query = "NonexistentMovie";
        var emptyMoviesList = new MoviesList { Results = new List<MovieSummaryDto>() };
        var result = new Result<MoviesList>(emptyMoviesList);
        _mockMovieService
            .Setup(s => s.SearchMoviesByTitleAsync(query, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchMoviesAsync(query);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(emptyMoviesList);
    }

    [Fact]
    public async Task SearchMoviesAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var query = "Matrix";
        var exception = new Exception("Database error");
        var result = new Result<MoviesList>(exception);
        _mockMovieService
            .Setup(s => s.SearchMoviesByTitleAsync(query, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchMoviesAsync(query);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithNegativeSkip_ReturnsBadRequest()
    {
        // Arrange
        var query = "Matrix";
        var skip = -1;
        var take = 50;

        // Act
        var actionResult = await _controller.SearchMoviesAsync(query, skip, take);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be("Skip parameter must be non-negative.");
    }

    [Fact]
    public async Task SearchMoviesAsync_WithZeroTake_ReturnsBadRequest()
    {
        // Arrange
        var query = "Matrix";
        var skip = 0;
        var take = 0;

        // Act
        var actionResult = await _controller.SearchMoviesAsync(query, skip, take);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be("Take parameter must be positive.");
    }

    [Fact]
    public async Task SearchMoviesAsync_WithNegativeTake_ReturnsBadRequest()
    {
        // Arrange
        var query = "Matrix";
        var skip = 0;
        var take = -10;

        // Act
        var actionResult = await _controller.SearchMoviesAsync(query, skip, take);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be("Take parameter must be positive.");
    }

    [Fact]
    public async Task SearchMoviesAsync_WithQueryAndSortByTitle_CallsServiceWithSortParameters()
    {
        // Arrange
        var query = "Matrix";
        var sortBy = "title";
        var sortOrder = "asc";
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.SearchMoviesByTitleAsync(query, 0, 50, sortBy, sortOrder, TestUserId))
            .ReturnsAsync(result);

        // Act
        await _controller.SearchMoviesAsync(query, sortBy: sortBy, sortOrder: sortOrder);

        // Assert
        _mockMovieService.Verify(s => s.SearchMoviesByTitleAsync(query, 0, 50, sortBy, sortOrder, TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithQueryAndSortByReleasedDate_CallsServiceWithSortParameters()
    {
        // Arrange
        var query = "Matrix";
        var sortBy = "releasedDate";
        var sortOrder = "desc";
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.SearchMoviesByTitleAsync(query, 0, 50, sortBy, sortOrder, TestUserId))
            .ReturnsAsync(result);

        // Act
        await _controller.SearchMoviesAsync(query, sortBy: sortBy, sortOrder: sortOrder);

        // Assert
        _mockMovieService.Verify(s => s.SearchMoviesByTitleAsync(query, 0, 50, sortBy, sortOrder, TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithQueryAndAllParameters_CallsServiceWithAllParameters()
    {
        // Arrange
        var query = "Matrix";
        var skip = 10;
        var take = 20;
        var sortBy = "title";
        var sortOrder = "desc";
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.SearchMoviesByTitleAsync(query, skip, take, sortBy, sortOrder, TestUserId))
            .ReturnsAsync(result);

        // Act
        await _controller.SearchMoviesAsync(query, skip, take, sortBy, sortOrder);

        // Assert
        _mockMovieService.Verify(s => s.SearchMoviesByTitleAsync(query, skip, take, sortBy, sortOrder, TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithQueryAndInvalidSortBy_ReturnsBadRequest()
    {
        // Arrange
        var query = "Matrix";
        var invalidSortBy = "invalidSortBy";
        var sortOrder = "asc";

        // Act
        var actionResult = await _controller.SearchMoviesAsync(query, sortBy: invalidSortBy, sortOrder: sortOrder);

        // Assert
        // 無効な sortBy が指定された場合は 400 を返すことを検証する
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task SearchMoviesAsync_WithQueryAndInvalidSortOrder_ReturnsBadRequest()
    {
        // Arrange
        var query = "Matrix";
        var sortBy = "title";
        var invalidSortOrder = "invalidOrder";

        // Act
        var actionResult = await _controller.SearchMoviesAsync(query, sortBy: sortBy, sortOrder: invalidSortOrder);

        // Assert
        // 無効な sortOrder が指定された場合は 400 を返すことを検証する
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }
    #endregion

    #region GetMovieByExternalIdAsync Tests

    [Fact]
    public async Task GetMovieByExternalIdAsync_WhenSuccessful_ReturnsOkWithMovie()
    {
        // Arrange
        var provider = "tmdb";
        var externalId = "12345";
        var expectedMovie = new MovieDetailDto { Id = 1, Title = "Test Movie", OriginalTitle = "Test Movie" };
        var result = new Result<MovieDetailDto>(expectedMovie);
        _mockMovieService
            .Setup(s => s.GetMovieByExternalIdAsync(ExternalProvider.Tmdb, externalId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetMovieByExternalIdAsync(provider, externalId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedMovie);
    }

    [Fact]
    public async Task GetMovieByExternalIdAsync_WhenMovieNotFound_ReturnsNotFound()
    {
        // Arrange
        var provider = "tmdb";
        var externalId = "99999";
        var exception = new KeyNotFoundException("Movie not found");
        var result = new Result<MovieDetailDto>(exception);
        _mockMovieService
            .Setup(s => s.GetMovieByExternalIdAsync(ExternalProvider.Tmdb, externalId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetMovieByExternalIdAsync(provider, externalId);

        // Assert
        actionResult.Result.Should().BeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task GetMovieByExternalIdAsync_WithInvalidProvider_ReturnsBadRequest()
    {
        // Arrange
        var provider = "invalid_provider";
        var externalId = "12345";

        // Act
        var actionResult = await _controller.GetMovieByExternalIdAsync(provider, externalId);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().NotBeNull();
        badRequestResult.Value.ToString().Should().Contain("Invalid provider");
    }

    [Fact]
    public async Task GetMovieByExternalIdAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var provider = "imdb";
        var externalId = "tt1234567";
        var exception = new Exception("Database error");
        var result = new Result<MovieDetailDto>(exception);
        _mockMovieService
            .Setup(s => s.GetMovieByExternalIdAsync(ExternalProvider.Imdb, externalId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetMovieByExternalIdAsync(provider, externalId);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    private MoviesController CreateController(string? oid = "00000000-0000-0000-0000-000000000001")
    {
        var claims = new List<Claim>();
        if (oid != null)
        {
            claims.Add(new Claim("app_user_id", oid));
        }

        var identity = new ClaimsIdentity(claims, Microsoft.Extensions.Hosting.FirebaseHumanDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        var controller = new MoviesController(
            TestUserContext.Firebase,
            _mockMovieService.Object,
            _mockLogger.Object);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };

        return controller;
    }

    #region SearchMoviesAsync - reviewScore ソート Tests

    [Fact]
    public async Task SearchMoviesAsync_WithNoQuery_WithReviewScoreSort_ResolvesUserAndCallsServiceWithUserId()
    {
        // Arrange
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(0, 50, "reviewScore", "desc", null, null, TestUserId))
            .ReturnsAsync(result);

        var controller = CreateController();

        // Act
        var actionResult = await controller.SearchMoviesAsync(null, sortBy: "reviewScore", sortOrder: "desc");

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockMovieService.Verify(s => s.GetMoviesAsync(0, 50, "reviewScore", "desc", null, null, TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithQuery_WithReviewScoreSort_ResolvesUserAndCallsSearchServiceWithUserId()
    {
        // Arrange
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.SearchMoviesByTitleAsync("Matrix", 0, 50, "reviewScore", "asc", TestUserId))
            .ReturnsAsync(result);

        var controller = CreateController();

        // Act
        var actionResult = await controller.SearchMoviesAsync("Matrix", sortBy: "reviewScore", sortOrder: "asc");

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockMovieService.Verify(s => s.SearchMoviesByTitleAsync("Matrix", 0, 50, "reviewScore", "asc", TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithReviewScoreSort_WhenNoAppUserIdClaim_ReturnsUnauthorized()
    {
        // Arrange: app_user_id クレームなし
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.SearchMoviesAsync(null, sortBy: "reviewScore");

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    #endregion

    #region SearchMoviesAsync - ownedOnly フィルタ Tests

    [Fact]
    public async Task SearchMoviesAsync_WithNoQuery_WithOwnedOnly_CallsServiceWithUserIdAndOwnedOnly()
    {
        // Arrange
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(0, 50, null, null, null, null, TestUserId, true))
            .ReturnsAsync(result);

        var controller = CreateController();

        // Act
        var actionResult = await controller.SearchMoviesAsync(null, ownedOnly: true);

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockMovieService.Verify(s => s.GetMoviesAsync(0, 50, null, null, null, null, TestUserId, true), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithQuery_WithOwnedOnly_CallsSearchServiceWithUserIdAndOwnedOnly()
    {
        // Arrange
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.SearchMoviesByTitleAsync("Matrix", 0, 50, null, null, TestUserId, true))
            .ReturnsAsync(result);

        var controller = CreateController();

        // Act
        var actionResult = await controller.SearchMoviesAsync("Matrix", ownedOnly: true);

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockMovieService.Verify(s => s.SearchMoviesByTitleAsync("Matrix", 0, 50, null, null, TestUserId, true), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithOwnedOnly_WhenNoAppUserIdClaim_ReturnsUnauthorized()
    {
        // Arrange: app_user_id クレームなし
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.SearchMoviesAsync(null, ownedOnly: true);

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task SearchMoviesAsync_WithAuthenticatedUser_PassesUserIdForUserContextEnrichment()
    {
        // Arrange: 認証済みユーザーは ownedOnly なしでも userId が引き渡されること
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(0, 50, null, null, null, null, TestUserId, false))
            .ReturnsAsync(result);

        var controller = CreateController();

        // Act
        var actionResult = await controller.SearchMoviesAsync(null);

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockMovieService.Verify(s => s.GetMoviesAsync(0, 50, null, null, null, null, TestUserId, false), Times.Once);
    }

    #endregion

    #region SearchMoviesAsync - wishlistOnly フィルタ Tests

    [Fact]
    public async Task SearchMoviesAsync_WithNoQuery_WithWishlistOnly_CallsServiceWithUserIdAndWishlistOnly()
    {
        // Arrange
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(0, 50, null, null, null, null, TestUserId, false, true))
            .ReturnsAsync(result);

        var controller = CreateController();

        // Act
        var actionResult = await controller.SearchMoviesAsync(null, wishlistOnly: true);

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockMovieService.Verify(s => s.GetMoviesAsync(0, 50, null, null, null, null, TestUserId, false, true), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithQuery_WithWishlistOnly_CallsSearchServiceWithUserIdAndWishlistOnly()
    {
        // Arrange
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.SearchMoviesByTitleAsync("Matrix", 0, 50, null, null, TestUserId, false, true))
            .ReturnsAsync(result);

        var controller = CreateController();

        // Act
        var actionResult = await controller.SearchMoviesAsync("Matrix", wishlistOnly: true);

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockMovieService.Verify(s => s.SearchMoviesByTitleAsync("Matrix", 0, 50, null, null, TestUserId, false, true), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithWishlistOnly_WhenNoAppUserIdClaim_ReturnsUnauthorized()
    {
        // Arrange: app_user_id クレームなし
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.SearchMoviesAsync(null, wishlistOnly: true);

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task SearchMoviesAsync_WithWishlistedAtSort_CallsServiceWithWishlistedAtSort()
    {
        // Arrange: Wishlist ページの既定クエリ（wishlistOnly + wishlistedAt 降順）
        var result = new Result<MoviesList>(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(0, 50, "wishlistedAt", "desc", null, null, TestUserId, false, true))
            .ReturnsAsync(result);

        var controller = CreateController();

        // Act
        var actionResult = await controller.SearchMoviesAsync(null, sortBy: "wishlistedAt", sortOrder: "desc", wishlistOnly: true);

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockMovieService.Verify(s => s.GetMoviesAsync(0, 50, "wishlistedAt", "desc", null, null, TestUserId, false, true), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesAsync_WithWishlistedAtSort_WithoutWishlistOnly_ReturnsBadRequest()
    {
        // Arrange: wishlistOnly=false のときに sortBy=wishlistedAt を指定した場合は契約違反として 400 を返す
        var controller = CreateController();

        // Act
        var actionResult = await controller.SearchMoviesAsync(null, sortBy: "wishlistedAt");

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
        _mockMovieService.Verify(
            s => s.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<Guid?>(), It.IsAny<bool>(), It.IsAny<bool>()),
            Times.Never);
    }

    #endregion

    #region UpdateMovieBasicInfoAsync (PATCH) Tests

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenSuccessful_ReturnsOkWithMovieDetail()
    {
        // Arrange
        var expectedMovie = new MovieDetailDto { Id = 10, Title = "新しい邦題", OriginalTitle = "New Original" };
        _mockMovieService
            .Setup(s => s.UpdateMovieBasicInfoAsync(10, It.IsAny<MovieBasicInfoUpdateDto>()))
            .ReturnsAsync(new Result<MovieDetailDto>(expectedMovie));

        var dto = new MovieBasicInfoUpdateDto { Title = "新しい邦題" };

        // Act
        var actionResult = await _controller.UpdateMovieBasicInfoAsync(10, dto);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedMovie);
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenValidationFails_ReturnsBadRequest()
    {
        // Arrange
        _mockMovieService
            .Setup(s => s.UpdateMovieBasicInfoAsync(10, It.IsAny<MovieBasicInfoUpdateDto>()))
            .ReturnsAsync(new Result<MovieDetailDto>(new ArgumentException("タイトルは必須です。")));

        var dto = new MovieBasicInfoUpdateDto { Title = "  " };

        // Act
        var actionResult = await _controller.UpdateMovieBasicInfoAsync(10, dto);

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenMovieNotFound_ReturnsNotFound()
    {
        // Arrange
        _mockMovieService
            .Setup(s => s.UpdateMovieBasicInfoAsync(999, It.IsAny<MovieBasicInfoUpdateDto>()))
            .ReturnsAsync(new Result<MovieDetailDto>(new KeyNotFoundException("not found")));

        var dto = new MovieBasicInfoUpdateDto { Title = "タイトル" };

        // Act
        var actionResult = await _controller.UpdateMovieBasicInfoAsync(999, dto);

        // Assert
        actionResult.Result.Should().BeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_PassesTagIdsThroughToService()
    {
        // Arrange: DTO の TagIds がサービスへそのまま渡ること
        var expectedMovie = new MovieDetailDto { Id = 10, Title = "新しい邦題" };
        _mockMovieService
            .Setup(s => s.UpdateMovieBasicInfoAsync(10, It.Is<MovieBasicInfoUpdateDto>(d => d.TagIds != null && d.TagIds.SequenceEqual(new long[] { 1, 2 }))))
            .ReturnsAsync(new Result<MovieDetailDto>(expectedMovie));

        var dto = new MovieBasicInfoUpdateDto { Title = "新しい邦題", TagIds = new List<long> { 1, 2 } };

        // Act
        var actionResult = await _controller.UpdateMovieBasicInfoAsync(10, dto);

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
    }

    #endregion

    #region AddCreditAsync / RemoveCreditAsync Tests

    [Fact]
    public async Task AddCreditAsync_WhenSuccessful_ReturnsOkWithMovieDetail()
    {
        // Arrange
        var expectedMovie = new MovieDetailDto { Id = 10, Title = "Test", OriginalTitle = "Test" };
        _mockMovieService
            .Setup(s => s.AddCreditAsync(10, It.IsAny<MovieCreditInputDto>()))
            .ReturnsAsync(new Result<MovieDetailDto>(expectedMovie));

        var dto = new MovieCreditInputDto { PersonId = 42, Role = CreditRole.Cinematographer };

        // Act
        var actionResult = await _controller.AddCreditAsync(10, dto);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedMovie);
    }

    [Fact]
    public async Task AddCreditAsync_WhenValidationFails_ReturnsBadRequest()
    {
        // Arrange
        _mockMovieService
            .Setup(s => s.AddCreditAsync(10, It.IsAny<MovieCreditInputDto>()))
            .ReturnsAsync(new Result<MovieDetailDto>(new ArgumentException("役名は必須です。")));

        var dto = new MovieCreditInputDto { PersonId = 42, Role = CreditRole.Cast, CharacterName = "" };

        // Act
        var actionResult = await _controller.AddCreditAsync(10, dto);

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task AddCreditAsync_WhenMovieNotFound_ReturnsNotFound()
    {
        // Arrange
        _mockMovieService
            .Setup(s => s.AddCreditAsync(999, It.IsAny<MovieCreditInputDto>()))
            .ReturnsAsync(new Result<MovieDetailDto>(new KeyNotFoundException("not found")));

        var dto = new MovieCreditInputDto { PersonId = 42, Role = CreditRole.Director };

        // Act
        var actionResult = await _controller.AddCreditAsync(999, dto);

        // Assert
        actionResult.Result.Should().BeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task AddCreditAsync_WhenDuplicateCredit_ReturnsConflict()
    {
        // Arrange
        _mockMovieService
            .Setup(s => s.AddCreditAsync(10, It.IsAny<MovieCreditInputDto>()))
            .ReturnsAsync(new Result<MovieDetailDto>(new ConflictException("既に登録されています。")));

        var dto = new MovieCreditInputDto { PersonId = 1, Role = CreditRole.Director };

        // Act
        var actionResult = await _controller.AddCreditAsync(10, dto);

        // Assert
        actionResult.Result.Should().BeOfType<ConflictObjectResult>();
    }

    [Fact]
    public async Task RemoveCreditAsync_WhenSuccessful_ReturnsNoContent()
    {
        // Arrange
        _mockMovieService
            .Setup(s => s.RemoveCreditAsync(10, 42, CreditRole.Cast))
            .ReturnsAsync(new Result<bool>(true));

        // Act
        var actionResult = await _controller.RemoveCreditAsync(10, 42, "Cast");

        // Assert
        actionResult.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task RemoveCreditAsync_WithCaseInsensitiveRole_ParsesRoleAndReturnsNoContent()
    {
        // Arrange: role パラメータは大文字小文字を区別しないこと
        _mockMovieService
            .Setup(s => s.RemoveCreditAsync(10, 42, CreditRole.Cinematographer))
            .ReturnsAsync(new Result<bool>(true));

        // Act
        var actionResult = await _controller.RemoveCreditAsync(10, 42, "cinematographer");

        // Assert
        actionResult.Should().BeOfType<NoContentResult>();
        _mockMovieService.Verify(s => s.RemoveCreditAsync(10, 42, CreditRole.Cinematographer), Times.Once);
    }

    [Fact]
    public async Task RemoveCreditAsync_WithInvalidRole_ReturnsBadRequest()
    {
        // Act: 不正な role 値
        var actionResult = await _controller.RemoveCreditAsync(10, 42, "invalid-role");

        // Assert
        actionResult.Should().BeOfType<BadRequestObjectResult>();
        _mockMovieService.Verify(
            s => s.RemoveCreditAsync(It.IsAny<long>(), It.IsAny<long>(), It.IsAny<CreditRole>()),
            Times.Never);
    }

    [Fact]
    public async Task RemoveCreditAsync_WhenCreditNotFound_ReturnsNotFound()
    {
        // Arrange
        _mockMovieService
            .Setup(s => s.RemoveCreditAsync(10, 99, CreditRole.Editor))
            .ReturnsAsync(new Result<bool>(new KeyNotFoundException("not found")));

        // Act
        var actionResult = await _controller.RemoveCreditAsync(10, 99, "Editor");

        // Assert
        actionResult.Should().BeOfType<NotFoundObjectResult>();
    }

    #endregion

    #region AddExternalIdAsync / RemoveExternalIdAsync Tests

    [Fact]
    public async Task AddExternalIdAsync_WhenSuccessful_ReturnsOkWithMovieDetail()
    {
        // Arrange
        var expectedMovie = new MovieDetailDto { Id = 10, Title = "Test", OriginalTitle = "Test" };
        _mockMovieService
            .Setup(s => s.AddExternalIdAsync(10, It.IsAny<ExternalServiceIdRegisterDTO>()))
            .ReturnsAsync(new Result<MovieDetailDto>(expectedMovie));

        var dto = new ExternalServiceIdRegisterDTO { Provider = ExternalProvider.Letterboxd, ExternalId = "some-film" };

        // Act
        var actionResult = await _controller.AddExternalIdAsync(10, dto);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedMovie);
    }

    [Fact]
    public async Task AddExternalIdAsync_WhenValidationFails_ReturnsBadRequest()
    {
        // Arrange
        _mockMovieService
            .Setup(s => s.AddExternalIdAsync(10, It.IsAny<ExternalServiceIdRegisterDTO>()))
            .ReturnsAsync(new Result<MovieDetailDto>(new ArgumentException("外部IDは必須です。")));

        var dto = new ExternalServiceIdRegisterDTO { Provider = ExternalProvider.Tmdb, ExternalId = " " };

        // Act
        var actionResult = await _controller.AddExternalIdAsync(10, dto);

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task AddExternalIdAsync_WhenMovieNotFound_ReturnsNotFound()
    {
        // Arrange
        _mockMovieService
            .Setup(s => s.AddExternalIdAsync(999, It.IsAny<ExternalServiceIdRegisterDTO>()))
            .ReturnsAsync(new Result<MovieDetailDto>(new KeyNotFoundException("not found")));

        var dto = new ExternalServiceIdRegisterDTO { Provider = ExternalProvider.Tmdb, ExternalId = "123" };

        // Act
        var actionResult = await _controller.AddExternalIdAsync(999, dto);

        // Assert
        actionResult.Result.Should().BeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task AddExternalIdAsync_WhenSameProviderAlreadyRegistered_ReturnsConflict()
    {
        // Arrange
        _mockMovieService
            .Setup(s => s.AddExternalIdAsync(10, It.IsAny<ExternalServiceIdRegisterDTO>()))
            .ReturnsAsync(new Result<MovieDetailDto>(new ConflictException("既に登録されています。")));

        var dto = new ExternalServiceIdRegisterDTO { Provider = ExternalProvider.Tmdb, ExternalId = "123" };

        // Act
        var actionResult = await _controller.AddExternalIdAsync(10, dto);

        // Assert
        actionResult.Result.Should().BeOfType<ConflictObjectResult>();
    }

    [Fact]
    public async Task RemoveExternalIdAsync_WhenSuccessful_ReturnsNoContent()
    {
        // Arrange
        _mockMovieService
            .Setup(s => s.RemoveExternalIdAsync(10, 100))
            .ReturnsAsync(new Result<bool>(true));

        // Act
        var actionResult = await _controller.RemoveExternalIdAsync(10, 100);

        // Assert
        actionResult.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task RemoveExternalIdAsync_WhenExternalIdNotFound_ReturnsNotFound()
    {
        // Arrange
        _mockMovieService
            .Setup(s => s.RemoveExternalIdAsync(10, 999))
            .ReturnsAsync(new Result<bool>(new KeyNotFoundException("not found")));

        // Act
        var actionResult = await _controller.RemoveExternalIdAsync(10, 999);

        // Assert
        actionResult.Should().BeOfType<NotFoundObjectResult>();
    }

    #endregion

    #region GetMovieCoreDetailAsync Tests

    [Fact]
    public async Task GetMovieCoreDetailAsync_WhenMovieExists_ReturnsOkWithMovie()
    {
        // Arrange
        var movieId = 1L;
        var expectedMovie = new MovieDetailDto { Id = movieId, Title = "Test Movie" };
        _mockMovieService
            .Setup(s => s.GetMovieCoreDetailAsync(movieId))
            .ReturnsAsync(new Result<MovieDetailDto>(expectedMovie));

        // Act
        var actionResult = await _controller.GetMovieCoreDetailAsync(movieId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedMovie);
    }

    [Fact]
    public async Task GetMovieCoreDetailAsync_WhenMovieNotFound_ReturnsNotFound()
    {
        // Arrange
        var movieId = 999L;
        _mockMovieService
            .Setup(s => s.GetMovieCoreDetailAsync(movieId))
            .ReturnsAsync(new Result<MovieDetailDto>(new KeyNotFoundException()));

        // Act
        var actionResult = await _controller.GetMovieCoreDetailAsync(movieId);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {movieId} is not found.");
    }

    [Fact]
    public async Task GetMovieCoreDetailAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var movieId = 1L;
        var exception = new Exception("Database error");
        _mockMovieService
            .Setup(s => s.GetMovieCoreDetailAsync(movieId))
            .ReturnsAsync(new Result<MovieDetailDto>(exception));

        // Act
        var actionResult = await _controller.GetMovieCoreDetailAsync(movieId);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region GetMovieReviewScoresAsync Tests

    [Fact]
    public async Task GetMovieReviewScoresAsync_WhenMovieExists_ReturnsOkWithScores()
    {
        // Arrange
        var movieId = 1L;
        var expectedScores = new MovieExternalReviewScoresDto
        {
            TmdbReviewScore = 8.44m,
            TmdbVoteCount = 30234,
            ImdbReviewScore = 9.30m,
            ImdbVoteCount = 2845123,
        };
        _mockMovieService
            .Setup(s => s.GetMovieReviewScoresAsync(movieId))
            .ReturnsAsync(new Result<MovieExternalReviewScoresDto>(expectedScores));

        // Act
        var actionResult = await _controller.GetMovieReviewScoresAsync(movieId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var dto = okResult.Value.Should().BeOfType<MovieExternalReviewScoresDto>().Subject;
        dto.TmdbReviewScore.Should().Be(8.44m);
        dto.TmdbVoteCount.Should().Be(30234);
        dto.ImdbReviewScore.Should().Be(9.30m);
        dto.ImdbVoteCount.Should().Be(2845123);
    }

    [Fact]
    public async Task GetMovieReviewScoresAsync_WhenMovieNotFound_ReturnsNotFound()
    {
        // Arrange
        var movieId = 999L;
        _mockMovieService
            .Setup(s => s.GetMovieReviewScoresAsync(movieId))
            .ReturnsAsync(new Result<MovieExternalReviewScoresDto>(new KeyNotFoundException()));

        // Act
        var actionResult = await _controller.GetMovieReviewScoresAsync(movieId);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {movieId} is not found.");
    }

    [Fact]
    public async Task GetMovieReviewScoresAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var movieId = 1L;
        var exception = new Exception("Database error");
        _mockMovieService
            .Setup(s => s.GetMovieReviewScoresAsync(movieId))
            .ReturnsAsync(new Result<MovieExternalReviewScoresDto>(exception));

        // Act
        var actionResult = await _controller.GetMovieReviewScoresAsync(movieId);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region GetMovieWatchProvidersAsync Tests

    [Fact]
    public async Task GetMovieWatchProvidersAsync_WhenMovieExists_ReturnsOkWithProviders()
    {
        // Arrange
        var movieId = 1L;
        var expectedProviders = new MovieWatchProvidersResponseDto
        {
            WatchPageUrl = "https://www.themoviedb.org/movie/550/watch?locale=JP",
            WatchProviders = new List<MovieWatchProviderGroupDto>
            {
                new()
                {
                    OfferType = "flatrate",
                    Label = "定額見放題",
                    Providers = new List<MovieWatchProviderDto>
                    {
                        new() { ProviderId = 8, Name = "Netflix", LogoUrl = "https://image.tmdb.org/t/p/original/logo.jpg" },
                    }
                }
            }
        };
        _mockMovieService
            .Setup(s => s.GetMovieWatchProvidersAsync(movieId))
            .ReturnsAsync(new Result<MovieWatchProvidersResponseDto>(expectedProviders));

        // Act
        var actionResult = await _controller.GetMovieWatchProvidersAsync(movieId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var dto = okResult.Value.Should().BeOfType<MovieWatchProvidersResponseDto>().Subject;
        dto.WatchPageUrl.Should().Be("https://www.themoviedb.org/movie/550/watch?locale=JP");
        dto.WatchProviders.Should().ContainSingle();
        dto.WatchProviders[0].OfferType.Should().Be("flatrate");
        dto.WatchProviders[0].Label.Should().Be("定額見放題");
        dto.WatchProviders[0].Providers[0].Name.Should().Be("Netflix");
    }

    [Fact]
    public async Task GetMovieWatchProvidersAsync_WhenMovieNotFound_ReturnsNotFound()
    {
        // Arrange
        var movieId = 999L;
        _mockMovieService
            .Setup(s => s.GetMovieWatchProvidersAsync(movieId))
            .ReturnsAsync(new Result<MovieWatchProvidersResponseDto>(new KeyNotFoundException()));

        // Act
        var actionResult = await _controller.GetMovieWatchProvidersAsync(movieId);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {movieId} is not found.");
    }

    [Fact]
    public async Task GetMovieWatchProvidersAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var movieId = 1L;
        var exception = new Exception("Database error");
        _mockMovieService
            .Setup(s => s.GetMovieWatchProvidersAsync(movieId))
            .ReturnsAsync(new Result<MovieWatchProvidersResponseDto>(exception));

        // Act
        var actionResult = await _controller.GetMovieWatchProvidersAsync(movieId);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion
}
