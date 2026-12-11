using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Controllers;
using DotNext;
using MovieCollector.Shared.DTOs;
using System;

namespace MovieCollector.Tests.Controllers;

public class SeriesControllerTests
{
    private readonly Mock<ILogger<SeriesController>> _mockLogger;
    private readonly Mock<ISeriesService> _mockSeriesService;
    private readonly Mock<IMovieService> _mockMovieService;
    private readonly SeriesController _controller;

    public SeriesControllerTests()
    {
        _mockLogger = new Mock<ILogger<SeriesController>>();
        _mockSeriesService = new Mock<ISeriesService>();
        _mockMovieService = new Mock<IMovieService>();
        _controller = new SeriesController(_mockLogger.Object, _mockSeriesService.Object, _mockMovieService.Object);
    }

    #region Get Tests

    [Fact]
    public async Task Get_WhenSuccessful_ReturnsOkWithSeries()
    {
        // Arrange
        var expectedSeries = new List<SeriesDTO>
        {
            new() { Id = 1, Name = "Marvel Cinematic Universe" },
            new() { Id = 2, Name = "Star Wars" }
        };
        var result = new Result<List<SeriesDTO>>(expectedSeries);
        _mockSeriesService
            .Setup(s => s.GetSeriesAsync())
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Get();

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedSeries);
    }

    [Fact]
    public async Task Get_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var exception = new Exception("Database error");
        var result = new Result<List<SeriesDTO>>(exception);
        _mockSeriesService
            .Setup(s => s.GetSeriesAsync())
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Get();

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region GetById Tests

    [Fact]
    public async Task GetById_WhenSeriesExists_ReturnsOkWithSeries()
    {
        // Arrange
        var seriesId = 1L;
        var expectedMovies = new List<MovieSummaryDto>();
        var expectedSeries = new SeriesDTO
        {
            Id = 1,
            Name = "Marvel Cinematic Universe",
            MovieCount = expectedMovies.Count,
            Movies = expectedMovies,
        };
        var result = new Result<SeriesDTO>(expectedSeries);
        _mockSeriesService
            .Setup(s => s.GetSeriesByIdAsync(seriesId))
            .ReturnsAsync(result);
        var moviesResult = new Result<MoviesList>(new MoviesList
        {
            Page = 1,
            TotalPage = 1,
            TotalResults = expectedMovies.Count,
            Results = expectedMovies,
        });
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(
                It.IsAny<int>(),
                It.IsAny<int>(),
                It.IsAny<string?>(),
                It.IsAny<string?>(),
                It.IsAny<int?>(),
                It.IsAny<int?>(),
                It.IsAny<Guid?>()))
            .ReturnsAsync(moviesResult);

        // Act
        var actionResult = await _controller.GetById(seriesId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedSeries);
    }

    [Fact]
    public async Task GetById_WhenSeriesNotFound_ReturnsNotFound()
    {
        // Arrange
        var seriesId = 999L;
        var result = new Result<SeriesDTO>(new KeyNotFoundException());
        _mockSeriesService
            .Setup(s => s.GetSeriesByIdAsync(seriesId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetById(seriesId);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {seriesId} is not found.");
    }

    [Fact]
    public async Task GetById_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var seriesId = 1L;
        var exception = new Exception("Database error");
        var result = new Result<SeriesDTO>(exception);
        _mockSeriesService
            .Setup(s => s.GetSeriesByIdAsync(seriesId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetById(seriesId);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region Post Tests

    [Fact]
    public async Task Post_WhenSuccessful_ReturnsCreatedAtAction()
    {
        // Arrange
        var seriesDto = new SeriesDTO { Name = "New Series" };
        var createdSeries = new SeriesDTO { Id = 1, Name = "New Series" };
        var result = new Result<SeriesDTO>(createdSeries);
        _mockSeriesService
            .Setup(s => s.AddSeriesAsync(seriesDto))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Post(seriesDto);

        // Assert
        var createdResult = actionResult.Result.Should().BeOfType<CreatedAtActionResult>().Subject;
        createdResult.Value.Should().BeEquivalentTo(createdSeries);
        createdResult.ActionName.Should().Be(nameof(SeriesController.GetById));
    }

    [Fact]
    public async Task Post_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var seriesDto = new SeriesDTO { Name = "New Series" };
        var exception = new Exception("Validation error");
        var result = new Result<SeriesDTO>(exception);
        _mockSeriesService
            .Setup(s => s.AddSeriesAsync(seriesDto))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Post(seriesDto);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region Put Tests

    [Fact]
    public async Task Put_WhenSuccessful_ReturnsOkWithUpdatedSeries()
    {
        // Arrange
        var seriesId = 1;
        var seriesDto = new SeriesDTO { Name = "Updated Series" };
        var updatedSeries = new SeriesDTO { Id = seriesId, Name = "Updated Series" };
        var result = new Result<SeriesDTO>(updatedSeries);
        _mockSeriesService
            .Setup(s => s.UpdateSeriesAsync(It.Is<SeriesDTO>(d => d.Id == seriesId)))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Put(seriesId, seriesDto);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(updatedSeries);
        seriesDto.Id.Should().Be(seriesId);
    }

    [Fact]
    public async Task Put_WhenSeriesNotFound_ReturnsNotFound()
    {
        // Arrange
        var seriesId = 999;
        var seriesDto = new SeriesDTO { Name = "Updated Series" };
        var result = new Result<SeriesDTO>(new KeyNotFoundException());
        _mockSeriesService
            .Setup(s => s.UpdateSeriesAsync(It.IsAny<SeriesDTO>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Put(seriesId, seriesDto);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {seriesId} is not found.");
    }

    [Fact]
    public async Task Put_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var seriesId = 1;
        var seriesDto = new SeriesDTO { Name = "Updated Series" };
        var exception = new Exception("Database error");
        var result = new Result<SeriesDTO>(exception);
        _mockSeriesService
            .Setup(s => s.UpdateSeriesAsync(It.IsAny<SeriesDTO>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Put(seriesId, seriesDto);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region PutMovieOrder Tests

    /// <summary>指定された映画 ID の順序をサービスに渡し、保存成功時に 204 を返すことを確認します。</summary>
    [Fact]
    public async Task PutMovieOrder_WhenSaved_PassesMovieIdsInOrderAndReturnsNoContent()
    {
        const int seriesId = 1;
        var movieIds = new long[] { 21, 8 };
        _mockSeriesService
            .Setup(s => s.SetMovieOrderAsync(seriesId, It.Is<IReadOnlyList<long>>(ids => ids.SequenceEqual(movieIds))))
            .ReturnsAsync(Result.FromValue(true));

        var actionResult = await _controller.PutMovieOrder(seriesId, movieIds);

        actionResult.Should().BeOfType<NoContentResult>();
        _mockSeriesService.Verify(
            s => s.SetMovieOrderAsync(seriesId, It.Is<IReadOnlyList<long>>(ids => ids.SequenceEqual(movieIds))),
            Times.Once);
    }

    /// <summary>シリーズの収録作品が一致しない場合に 409 を返すことを確認します。</summary>
    [Fact]
    public async Task PutMovieOrder_WhenMembershipChanged_ReturnsConflict()
    {
        const int seriesId = 1;
        var movieIds = new long[] { 21, 8 };
        _mockSeriesService
            .Setup(s => s.SetMovieOrderAsync(seriesId, movieIds))
            .ReturnsAsync(Result.FromValue(false));

        var actionResult = await _controller.PutMovieOrder(seriesId, movieIds);

        actionResult.Should().BeOfType<ConflictResult>();
    }

    /// <summary>対象のシリーズが存在しない場合に 404 を返すことを確認します。</summary>
    [Fact]
    public async Task PutMovieOrder_WhenSeriesNotFound_ReturnsNotFound()
    {
        const int seriesId = 999;
        var movieIds = new long[] { 21, 8 };
        _mockSeriesService
            .Setup(s => s.SetMovieOrderAsync(seriesId, movieIds))
            .ReturnsAsync(Result.FromException<bool>(new KeyNotFoundException()));

        var actionResult = await _controller.PutMovieOrder(seriesId, movieIds);

        actionResult.Should().BeOfType<NotFoundResult>();
    }

    /// <summary>予期しない保存エラーを 500 の ProblemDetails として返すことを確認します。</summary>
    [Fact]
    public async Task PutMovieOrder_WhenServiceFails_ReturnsInternalServerErrorProblem()
    {
        const int seriesId = 1;
        var movieIds = new long[] { 21, 8 };
        _mockSeriesService
            .Setup(s => s.SetMovieOrderAsync(seriesId, movieIds))
            .ReturnsAsync(Result.FromException<bool>(new InvalidOperationException("データベースの内部エラー")));

        var actionResult = await _controller.PutMovieOrder(seriesId, movieIds);

        var problemResult = actionResult.Should().BeOfType<ObjectResult>().Subject;
        problemResult.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        var problem = problemResult.Value.Should().BeOfType<ProblemDetails>().Subject;
        problem.Status.Should().Be(StatusCodes.Status500InternalServerError);
        problem.Detail.Should().Be("シリーズの並び順を保存できませんでした。");
    }

    #endregion

    #region Delete Tests

    [Fact]
    public async Task Delete_WhenSuccessful_ReturnsNoContent()
    {
        // Arrange
        var seriesId = 1;
        var result = new Result<bool>(true);
        _mockSeriesService
            .Setup(s => s.DeleteSeriesAsync(seriesId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Delete(seriesId);

        // Assert
        actionResult.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task Delete_WhenSeriesNotFound_ReturnsNotFound()
    {
        // Arrange
        var seriesId = 999;
        var result = new Result<bool>(new KeyNotFoundException());
        _mockSeriesService
            .Setup(s => s.DeleteSeriesAsync(seriesId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Delete(seriesId);

        // Assert
        var notFoundResult = actionResult.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {seriesId} is not found.");
    }

    [Fact]
    public async Task Delete_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var seriesId = 1;
        var exception = new Exception("Database error");
        var result = new Result<bool>(exception);
        _mockSeriesService
            .Setup(s => s.DeleteSeriesAsync(seriesId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Delete(seriesId);

        // Assert
        var badRequestResult = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region GetMoviesBySeriesId Tests

    [Fact]
    public async Task GetMoviesBySeriesId_WhenSuccessful_ReturnsOkWithMovies()
    {
        // Arrange
        var seriesId = 1;
        var expectedSeries = new SeriesDTO { Id = seriesId, Name = "Marvel Cinematic Universe" };
        var expectedMoviesList = new MoviesList
        {
            Page = 1,
            TotalPage = 1,
            TotalResults = 2,
            Results = new List<MovieSummaryDto>
            {
                new() { Id = 1, Title = "Iron Man", OriginalTitle = "Iron Man" },
                new() { Id = 2, Title = "The Avengers", OriginalTitle = "The Avengers" }
            }
        };
        _mockSeriesService
            .Setup(s => s.GetSeriesByIdAsync(seriesId))
            .ReturnsAsync(new Result<SeriesDTO>(expectedSeries));
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), seriesId))
            .ReturnsAsync(new Result<MoviesList>(expectedMoviesList));

        // Act
        var actionResult = await _controller.GetMoviesBySeriesId(seriesId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedMoviesList);
    }

    [Fact]
    public async Task GetMoviesBySeriesId_WhenSeriesNotFound_ReturnsNotFound()
    {
        // Arrange
        var seriesId = 999;
        _mockSeriesService
            .Setup(s => s.GetSeriesByIdAsync(seriesId))
            .ReturnsAsync(new Result<SeriesDTO>(new KeyNotFoundException()));

        // Act
        var actionResult = await _controller.GetMoviesBySeriesId(seriesId);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {seriesId} is not found.");
    }

    [Fact]
    public async Task GetMoviesBySeriesId_WhenSeriesCheckFails_ReturnsBadRequest()
    {
        // Arrange
        var seriesId = 1;
        var exception = new Exception("Database error");
        _mockSeriesService
            .Setup(s => s.GetSeriesByIdAsync(seriesId))
            .ReturnsAsync(new Result<SeriesDTO>(exception));

        // Act
        var actionResult = await _controller.GetMoviesBySeriesId(seriesId);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    [Fact]
    public async Task GetMoviesBySeriesId_WhenMovieServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var seriesId = 1;
        var expectedSeries = new SeriesDTO { Id = seriesId, Name = "Marvel Cinematic Universe" };
        var exception = new Exception("Database error");
        _mockSeriesService
            .Setup(s => s.GetSeriesByIdAsync(seriesId))
            .ReturnsAsync(new Result<SeriesDTO>(expectedSeries));
        _mockMovieService
            .Setup(s => s.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), seriesId))
            .ReturnsAsync(new Result<MoviesList>(exception));

        // Act
        var actionResult = await _controller.GetMoviesBySeriesId(seriesId);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region AddSeriesImage Tests

    /// <summary>
    /// テスト用に PNG のダミー画像ファイルを生成する。
    /// </summary>
    private static IFormFile CreateImageFile()
    {
        var stream = new MemoryStream(new byte[] { 1, 2, 3, 4 });
        return new FormFile(stream, 0, stream.Length, "file", "backdrop.png")
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/png",
        };
    }

    [Fact]
    public async Task AddSeriesImage_WhenImageTypeIsBackdrop_PassesImageTypeToService()
    {
        // Arrange
        var expectedSeries = new SeriesDTO { Id = 1, Name = "Star Wars", BackdropPath = "https://example.com/backdrop.png" };
        _mockSeriesService
            .Setup(s => s.AddSeriesImageAsync(1, It.IsAny<Stream>(), It.IsAny<string>(), "backdrop"))
            .ReturnsAsync(new Result<SeriesDTO>(expectedSeries));

        // Act
        var actionResult = await _controller.AddSeriesImage(1, CreateImageFile(), "backdrop");

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedSeries);
        _mockSeriesService.Verify(
            s => s.AddSeriesImageAsync(1, It.IsAny<Stream>(), It.IsAny<string>(), "backdrop"),
            Times.Once);
    }

    [Fact]
    public async Task AddSeriesImage_WhenImageTypeIsOmitted_PassesNullToService()
    {
        // Arrange
        var expectedSeries = new SeriesDTO { Id = 1, Name = "Star Wars", PosterPath = "https://example.com/poster.png" };
        _mockSeriesService
            .Setup(s => s.AddSeriesImageAsync(1, It.IsAny<Stream>(), It.IsAny<string>(), null))
            .ReturnsAsync(new Result<SeriesDTO>(expectedSeries));

        // Act
        var actionResult = await _controller.AddSeriesImage(1, CreateImageFile());

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockSeriesService.Verify(
            s => s.AddSeriesImageAsync(1, It.IsAny<Stream>(), It.IsAny<string>(), null),
            Times.Once);
    }

    [Fact]
    public async Task AddSeriesImage_WhenImageTypeIsUnsupported_ReturnsBadRequest()
    {
        // Act
        var actionResult = await _controller.AddSeriesImage(1, CreateImageFile(), "thumbnail");

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
        _mockSeriesService.Verify(
            s => s.AddSeriesImageAsync(
                It.IsAny<int>(), It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string?>()),
            Times.Never);
    }

    [Fact]
    public async Task AddSeriesImage_WhenSeriesNotFound_ReturnsNotFound()
    {
        // Arrange
        _mockSeriesService
            .Setup(s => s.AddSeriesImageAsync(99, It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string?>()))
            .ReturnsAsync(new Result<SeriesDTO>(new KeyNotFoundException()));

        // Act
        var actionResult = await _controller.AddSeriesImage(99, CreateImageFile(), "backdrop");

        // Assert
        actionResult.Result.Should().BeOfType<NotFoundObjectResult>();
    }

    #endregion
}
