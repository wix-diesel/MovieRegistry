using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Controllers;
using DotNext;

namespace MovieCollector.Tests.Controllers;

public class GenresControllerTests
{
    private readonly Mock<IGenreService> _mockGenreService;
    private readonly GenresController _controller;

    public GenresControllerTests()
    {
        _mockGenreService = new Mock<IGenreService>();
        _controller = new GenresController(_mockGenreService.Object);
    }

    #region Search Tests

    [Fact]
    public async Task Search_WhenSuccessful_ReturnsOkWithGenres()
    {
        // Arrange
        var expectedGenres = new List<GenreDTO>
        {
            new() { Id = 1, Name = "Action" },
            new() { Id = 2, Name = "Comedy" }
        };
        var result = new Result<List<GenreDTO>>(expectedGenres);
        _mockGenreService
            .Setup(s => s.SearchGenreDTOsAsync(null))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Search();

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedGenres);
    }

    [Fact]
    public async Task Search_WithQuery_ReturnsFilteredGenres()
    {
        // Arrange
        var filteredGenres = new List<GenreDTO>
        {
            new() { Id = 1, Name = "Action" },
            new() { Id = 3, Name = "Action Drama" }
        };
        var result = new Result<List<GenreDTO>>(filteredGenres);
        _mockGenreService
            .Setup(s => s.SearchGenreDTOsAsync("action"))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Search("action");

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var genres = okResult.Value.Should().BeAssignableTo<IEnumerable<GenreDTO>>().Subject;
        genres.Should().HaveCount(2);
        genres.Should().OnlyContain(g => g.Name!.Contains("Action", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Search_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var exception = new Exception("Database error");
        var result = new Result<List<GenreDTO>>(exception);
        _mockGenreService
            .Setup(s => s.SearchGenreDTOsAsync(null))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Search();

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
        var genreName = "Thriller";
        var createdGenre = new GenreDTO { Id = 1, Name = genreName };
        var result = new Result<GenreDTO>(createdGenre);
        _mockGenreService
            .Setup(s => s.AddGenreAsync(It.Is<GenreDTO>(g => g.Name == genreName)))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Post(genreName);

        // Assert
        var createdResult = actionResult.Result.Should().BeOfType<CreatedAtActionResult>().Subject;
        createdResult.Value.Should().BeEquivalentTo(createdGenre);
        createdResult.ActionName.Should().Be(nameof(GenresController.Search));
    }

    [Fact]
    public async Task Post_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var genreName = "Thriller";
        var exception = new Exception("Duplicate genre");
        var result = new Result<GenreDTO>(exception);
        _mockGenreService
            .Setup(s => s.AddGenreAsync(It.IsAny<GenreDTO>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Post(genreName);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region Put Tests

    [Fact]
    public async Task Put_WhenSuccessful_ReturnsOkWithUpdatedGenre()
    {
        // Arrange
        var genreId = 1;
        var genreName = "Updated Action";
        var updatedGenre = new GenreDTO { Id = genreId, Name = genreName };
        var result = new Result<GenreDTO>(updatedGenre);
        _mockGenreService
            .Setup(s => s.UpdateGenreAsync(It.Is<GenreDTO>(g => g.Id == genreId && g.Name == genreName)))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Put(genreId, genreName);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(updatedGenre);
    }

    [Fact]
    public async Task Put_WhenGenreNotFound_ReturnsNotFound()
    {
        // Arrange
        var genreId = 999;
        var genreName = "Non-existent Genre";
        var result = new Result<GenreDTO>(new KeyNotFoundException());
        _mockGenreService
            .Setup(s => s.UpdateGenreAsync(It.IsAny<GenreDTO>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Put(genreId, genreName);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {genreId} is not found.");
    }

    [Fact]
    public async Task Put_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var genreId = 1;
        var genreName = "Updated Genre";
        var exception = new Exception("Database error");
        var result = new Result<GenreDTO>(exception);
        _mockGenreService
            .Setup(s => s.UpdateGenreAsync(It.IsAny<GenreDTO>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Put(genreId, genreName);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region Delete Tests

    [Fact]
    public async Task Delete_WhenSuccessful_ReturnsNoContent()
    {
        // Arrange
        var genreId = 1;
        var result = new Result<bool>(true);
        _mockGenreService
            .Setup(s => s.DeleteGenreAsync(genreId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Delete(genreId);

        // Assert
        actionResult.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task Delete_WhenGenreNotFound_ReturnsNotFound()
    {
        // Arrange
        var genreId = 999;
        var result = new Result<bool>(new KeyNotFoundException());
        _mockGenreService
            .Setup(s => s.DeleteGenreAsync(genreId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Delete(genreId);

        // Assert
        var notFoundResult = actionResult.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {genreId} is not found.");
    }

    [Fact]
    public async Task Delete_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var genreId = 1;
        var exception = new Exception("Database error");
        var result = new Result<bool>(exception);
        _mockGenreService
            .Setup(s => s.DeleteGenreAsync(genreId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Delete(genreId);

        // Assert
        var badRequestResult = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region PostBulk Tests

    [Fact]
    public async Task PostBulk_WhenSuccessful_ReturnsCreatedAtAction()
    {
        // Arrange
        var genreNames = new List<string> { "Action", "Comedy" };
        var createdGenres = new List<GenreDTO>
        {
            new() { Id = 1, Name = "Action" },
            new() { Id = 2, Name = "Comedy" }
        };
        var result = new Result<List<GenreDTO>>(createdGenres);
        _mockGenreService
            .Setup(s => s.AddGenresAsync(It.Is<List<GenreDTO>>(g => g.Count == 2)))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.PostBulk(genreNames);

        // Assert
        var createdResult = actionResult.Result.Should().BeOfType<CreatedAtActionResult>().Subject;
        createdResult.Value.Should().BeEquivalentTo(createdGenres);
        createdResult.ActionName.Should().Be(nameof(GenresController.Search));
    }

    [Fact]
    public async Task PostBulk_WhenEmptyList_ReturnsBadRequest()
    {
        // Act
        var actionResult = await _controller.PostBulk(new List<string>());

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task PostBulk_WhenNullList_ReturnsBadRequest()
    {
        // Act
        var actionResult = await _controller.PostBulk(null!);

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task PostBulk_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var genreNames = new List<string> { "Action" };
        var exception = new Exception("Database error");
        var result = new Result<List<GenreDTO>>(exception);
        _mockGenreService
            .Setup(s => s.AddGenresAsync(It.IsAny<List<GenreDTO>>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.PostBulk(genreNames);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception.Message);
    }

    #endregion
}

