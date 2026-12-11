using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Controllers;
using MovieCollector.Shared.Enums;
using DotNext;

namespace MovieCollector.Tests.Controllers;

public class TagsControllerTests
{
    private readonly Mock<ILogger<TagsController>> _mockLogger;
    private readonly Mock<ITagService> _mockTagService;
    private readonly TagsController _controller;

    public TagsControllerTests()
    {
        _mockLogger = new Mock<ILogger<TagsController>>();
        _mockTagService = new Mock<ITagService>();
        _controller = new TagsController(_mockLogger.Object, _mockTagService.Object);
    }

    #region GetTagsAsync Tests

    [Fact]
    public async Task GetTagsAsync_WhenSuccessful_ReturnsOkWithTags()
    {
        // Arrange
        var expectedTags = new List<TagDTO>
        {
            new() { Id = 1, Name = "Action" },
            new() { Id = 2, Name = "Drama" }
        };
        var result = new Result<List<TagDTO>>(expectedTags);
        _mockTagService
            .Setup(s => s.GetTagsAsync(TagKind.Movie))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetTagsAsync();

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedTags);
    }

    [Fact]
    public async Task GetTagsAsync_WhenKindOmitted_DefaultsToMovie()
    {
        var expectedTags = new List<TagDTO> { new() { Id = 1, Name = "Action", Kind = TagKind.Movie } };
        _mockTagService
            .Setup(s => s.GetTagsAsync(TagKind.Movie))
            .ReturnsAsync(new Result<List<TagDTO>>(expectedTags));

        var actionResult = await _controller.GetTagsAsync(kind: null);

        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockTagService.Verify(s => s.GetTagsAsync(TagKind.Movie), Times.Once);
    }

    [Fact]
    public async Task GetTagsAsync_WhenKindIsPerson_FiltersByPerson()
    {
        var expectedTags = new List<TagDTO> { new() { Id = 1, Name = "Veteran", Kind = TagKind.Person } };
        _mockTagService
            .Setup(s => s.GetTagsAsync(TagKind.Person))
            .ReturnsAsync(new Result<List<TagDTO>>(expectedTags));

        var actionResult = await _controller.GetTagsAsync(kind: "person");

        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedTags);
    }

    [Fact]
    public async Task GetTagAsync_WhenTagExists_ReturnsOkWithTag()
    {
        var expectedTag = new TagDTO { Id = 5, Name = "Action", Kind = TagKind.Movie };
        _mockTagService
            .Setup(s => s.GetTagByIdAsync(5))
            .ReturnsAsync(new Result<TagDTO>(expectedTag));

        var actionResult = await _controller.GetTagAsync(5);

        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedTag);
    }

    [Fact]
    public async Task GetTagAsync_WhenTagNotFound_ReturnsNotFound()
    {
        _mockTagService
            .Setup(s => s.GetTagByIdAsync(999))
            .ReturnsAsync(new Result<TagDTO>(new KeyNotFoundException("Tag not found")));

        var actionResult = await _controller.GetTagAsync(999);

        actionResult.Result.Should().BeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task GetTagAsync_WhenServiceFails_ReturnsBadRequest()
    {
        _mockTagService
            .Setup(s => s.GetTagByIdAsync(5))
            .ReturnsAsync(new Result<TagDTO>(new InvalidOperationException("failure")));

        var actionResult = await _controller.GetTagAsync(5);

        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task GetTagsAsync_WhenKindIsUser_ReturnsBadRequest()
    {
        var actionResult = await _controller.GetTagsAsync(kind: "user");

        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
        _mockTagService.Verify(s => s.GetTagsAsync(It.IsAny<TagKind>()), Times.Never);
    }

    [Fact]
    public async Task GetTagsAsync_WhenKindIsInvalid_ReturnsBadRequest()
    {
        var actionResult = await _controller.GetTagsAsync(kind: "invalid");

        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
        _mockTagService.Verify(s => s.GetTagsAsync(It.IsAny<TagKind>()), Times.Never);
    }

    [Fact]
    public async Task GetTagsAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var exception = new Exception("Database error");
        var result = new Result<List<TagDTO>>(exception);
        _mockTagService
            .Setup(s => s.GetTagsAsync(TagKind.Movie))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetTagsAsync();

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception.Message);
    }

    #endregion

    #region CreateTagAsync Tests

    [Fact]
    public async Task CreateTagAsync_WhenSuccessful_ReturnsOkWithCreatedTag()
    {
        // Arrange
        var tagName = "Comedy";
        var createdTag = new TagDTO { Id = 1, Name = tagName };
        var result = new Result<TagDTO>(createdTag);
        _mockTagService
            .Setup(s => s.AddTagAsync(It.Is<TagDTO>(t => t.Name == tagName), TagKind.Movie))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.CreateTagAsync(tagName);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(createdTag);
    }

    [Fact]
    public async Task CreateTagAsync_WhenKindIsPerson_PassesPersonKind()
    {
        var tagName = "Veteran";
        var createdTag = new TagDTO { Id = 1, Name = tagName, Kind = TagKind.Person };
        _mockTagService
            .Setup(s => s.AddTagAsync(It.IsAny<TagDTO>(), TagKind.Person))
            .ReturnsAsync(new Result<TagDTO>(createdTag));

        var actionResult = await _controller.CreateTagAsync(tagName, kind: "person");

        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockTagService.Verify(s => s.AddTagAsync(It.IsAny<TagDTO>(), TagKind.Person), Times.Once);
    }

    [Fact]
    public async Task CreateTagAsync_WhenKindIsInvalid_ReturnsBadRequest()
    {
        var actionResult = await _controller.CreateTagAsync("Comedy", kind: "user");

        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
        _mockTagService.Verify(s => s.AddTagAsync(It.IsAny<TagDTO>(), It.IsAny<TagKind>()), Times.Never);
    }

    [Fact]
    public async Task CreateTagAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var tagName = "Comedy";
        var exception = new Exception("Duplicate tag");
        var result = new Result<TagDTO>(exception);
        _mockTagService
            .Setup(s => s.AddTagAsync(It.IsAny<TagDTO>(), It.IsAny<TagKind>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.CreateTagAsync(tagName);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception.Message);
    }

    #endregion

    #region UpdateTagAsync Tests

    [Fact]
    public async Task UpdateTagAsync_WhenSuccessful_ReturnsOkWithUpdatedTag()
    {
        // Arrange
        var tagId = 1L;
        var tagName = "Updated Action";
        var updatedTag = new TagDTO { Id = tagId, Name = tagName };
        var result = new Result<TagDTO>(updatedTag);
        _mockTagService
            .Setup(s => s.UpdateTagAsync(It.Is<TagDTO>(t => t.Id == tagId && t.Name == tagName)))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.UpdateTagAsync(tagId, tagName);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(updatedTag);
    }

    [Fact]
    public async Task UpdateTagAsync_WhenTagNotFound_ReturnsNotFound()
    {
        // Arrange
        var tagId = 999L;
        var tagName = "Non-existent Tag";
        var result = new Result<TagDTO>(new KeyNotFoundException());
        _mockTagService
            .Setup(s => s.UpdateTagAsync(It.IsAny<TagDTO>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.UpdateTagAsync(tagId, tagName);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {tagId} is not found.");
    }

    [Fact]
    public async Task UpdateTagAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var tagId = 1L;
        var tagName = "Updated Tag";
        var exception = new Exception("Database error");
        var result = new Result<TagDTO>(exception);
        _mockTagService
            .Setup(s => s.UpdateTagAsync(It.IsAny<TagDTO>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.UpdateTagAsync(tagId, tagName);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception.Message);
    }

    #endregion

    #region DeleteTagAsync Tests

    [Fact]
    public async Task DeleteTagAsync_WhenSuccessful_ReturnsNoContent()
    {
        // Arrange
        var tagId = 1L;
        var result = new Result<bool>(true);
        _mockTagService
            .Setup(s => s.DeleteTagAsync(tagId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.DeleteTagAsync(tagId);

        // Assert
        actionResult.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task DeleteTagAsync_WhenTagNotFound_ReturnsNotFound()
    {
        // Arrange
        var tagId = 999L;
        var result = new Result<bool>(new KeyNotFoundException());
        _mockTagService
            .Setup(s => s.DeleteTagAsync(tagId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.DeleteTagAsync(tagId);

        // Assert
        var notFoundResult = actionResult.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {tagId} is not found.");
    }

    [Fact]
    public async Task DeleteTagAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var tagId = 1L;
        var exception = new Exception("Database error");
        var result = new Result<bool>(exception);
        _mockTagService
            .Setup(s => s.DeleteTagAsync(tagId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.DeleteTagAsync(tagId);

        // Assert
        var badRequestResult = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception.Message);
    }

    #endregion

    #region CreateTagsAsync Tests

    [Fact]
    public async Task CreateTagsAsync_WhenSuccessful_ReturnsOkWithCreatedTags()
    {
        // Arrange
        var tagNames = new List<string> { "Action", "Drama" };
        var createdTags = new List<TagDTO>
        {
            new() { Id = 1, Name = "Action" },
            new() { Id = 2, Name = "Drama" }
        };
        var result = new Result<List<TagDTO>>(createdTags);
        _mockTagService
            .Setup(s => s.AddTagsAsync(It.Is<List<TagDTO>>(t => t.Count == 2), TagKind.Movie))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.CreateTagsAsync(tagNames);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(createdTags);
    }

    [Fact]
    public async Task CreateTagsAsync_WhenKindIsPerson_PassesPersonKind()
    {
        var tagNames = new List<string> { "Veteran" };
        _mockTagService
            .Setup(s => s.AddTagsAsync(It.IsAny<List<TagDTO>>(), TagKind.Person))
            .ReturnsAsync(new Result<List<TagDTO>>(new List<TagDTO> { new() { Id = 1, Name = "Veteran", Kind = TagKind.Person } }));

        var actionResult = await _controller.CreateTagsAsync(tagNames, kind: "person");

        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockTagService.Verify(s => s.AddTagsAsync(It.IsAny<List<TagDTO>>(), TagKind.Person), Times.Once);
    }

    [Fact]
    public async Task CreateTagsAsync_WhenKindIsInvalid_ReturnsBadRequest()
    {
        var actionResult = await _controller.CreateTagsAsync(new List<string> { "Action" }, kind: "user");

        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
        _mockTagService.Verify(s => s.AddTagsAsync(It.IsAny<List<TagDTO>>(), It.IsAny<TagKind>()), Times.Never);
    }

    [Fact]
    public async Task CreateTagsAsync_WhenEmptyList_ReturnsBadRequest()
    {
        // Act
        var actionResult = await _controller.CreateTagsAsync(new List<string>());

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task CreateTagsAsync_WhenNullList_ReturnsBadRequest()
    {
        // Act
        var actionResult = await _controller.CreateTagsAsync(null!);

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task CreateTagsAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var tagNames = new List<string> { "Action" };
        var exception = new Exception("Database error");
        var result = new Result<List<TagDTO>>(exception);
        _mockTagService
            .Setup(s => s.AddTagsAsync(It.IsAny<List<TagDTO>>(), It.IsAny<TagKind>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.CreateTagsAsync(tagNames);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception.Message);
    }

    #endregion
}
