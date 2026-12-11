using DotNext;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Controllers;
using MovieCollector.Shared.DTOs;
using System.Security.Claims;

namespace MovieCollector.Tests.Controllers;

public class UserMovieWishlistControllerTests
{
    private static readonly Guid TestUserId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private readonly Mock<IUserMovieWishlistService> _mockWishlistService;
    private readonly Mock<ILogger<UserMovieWishlistController>> _mockLogger;

    public UserMovieWishlistControllerTests()
    {
        _mockWishlistService = new Mock<IUserMovieWishlistService>();
        _mockLogger = new Mock<ILogger<UserMovieWishlistController>>();
    }

    /// <summary>
    /// テスト用のコントローラを生成し、指定した oid クレームを設定します。
    /// </summary>
    private UserMovieWishlistController CreateController(string? oid = "00000000-0000-0000-0000-000000000001")
    {
        var claims = new List<Claim>();
        if (oid != null)
        {
            claims.Add(new Claim("app_user_id", oid));
        }

        var identity = new ClaimsIdentity(claims, Microsoft.Extensions.Hosting.FirebaseHumanDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        var controller = new UserMovieWishlistController(
            TestUserContext.Firebase,
            _mockWishlistService.Object,
            _mockLogger.Object);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };

        return controller;
    }

    #region GetWishlistAsync Tests

    [Fact]
    public async Task GetWishlistAsync_WhenRegistered_ReturnsOk()
    {
        // Arrange
        var movieId = 1L;
        var dto = new UserMovieWishlistDto { UserId = TestUserId, MovieId = movieId, CreatedAt = DateTime.UtcNow };

        _mockWishlistService
            .Setup(s => s.GetAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<UserMovieWishlistDto?>(dto));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetWishlistAsync(movieId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(dto);
    }

    [Fact]
    public async Task GetWishlistAsync_WhenNotRegistered_ReturnsNotFound()
    {
        // Arrange
        var movieId = 1L;

        _mockWishlistService
            .Setup(s => s.GetAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<UserMovieWishlistDto?>(value: null));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetWishlistAsync(movieId);

        // Assert
        actionResult.Result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task GetWishlistAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.GetWishlistAsync(1L);

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task GetWishlistAsync_WhenServiceFails_Returns500()
    {
        // Arrange
        var movieId = 1L;

        _mockWishlistService
            .Setup(s => s.GetAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<UserMovieWishlistDto?>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetWishlistAsync(movieId);

        // Assert
        var statusResult = actionResult.Result.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(500);
    }

    #endregion

    #region UpsertWishlistAsync Tests

    [Fact]
    public async Task UpsertWishlistAsync_WhenSuccessful_ReturnsOk()
    {
        // Arrange
        var movieId = 1L;
        var resultDto = new UserMovieWishlistDto { UserId = TestUserId, MovieId = movieId, CreatedAt = DateTime.UtcNow };

        _mockWishlistService
            .Setup(s => s.UpsertAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<UserMovieWishlistDto>(resultDto));

        var controller = CreateController();

        // Act
        var actionResult = await controller.UpsertWishlistAsync(movieId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(resultDto);
    }

    [Fact]
    public async Task UpsertWishlistAsync_WhenMovieNotFound_ReturnsNotFound()
    {
        // Arrange
        var movieId = 999L;

        _mockWishlistService
            .Setup(s => s.UpsertAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<UserMovieWishlistDto>(new KeyNotFoundException("映画が存在しません。")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.UpsertWishlistAsync(movieId);

        // Assert
        actionResult.Result.Should().BeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task UpsertWishlistAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.UpsertWishlistAsync(1L);

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task UpsertWishlistAsync_WhenServiceFails_Returns500()
    {
        // Arrange
        var movieId = 1L;

        _mockWishlistService
            .Setup(s => s.UpsertAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<UserMovieWishlistDto>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.UpsertWishlistAsync(movieId);

        // Assert
        var statusResult = actionResult.Result.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(500);
    }

    #endregion

    #region DeleteWishlistAsync Tests

    [Fact]
    public async Task DeleteWishlistAsync_WhenSuccessful_ReturnsNoContent()
    {
        // Arrange
        var movieId = 1L;

        _mockWishlistService
            .Setup(s => s.DeleteAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<bool>(true));

        var controller = CreateController();

        // Act
        var actionResult = await controller.DeleteWishlistAsync(movieId);

        // Assert
        actionResult.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task DeleteWishlistAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.DeleteWishlistAsync(1L);

        // Assert
        actionResult.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task DeleteWishlistAsync_WhenServiceFails_Returns500()
    {
        // Arrange
        var movieId = 1L;

        _mockWishlistService
            .Setup(s => s.DeleteAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<bool>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.DeleteWishlistAsync(movieId);

        // Assert
        var statusResult = actionResult.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(500);
    }

    #endregion
}
