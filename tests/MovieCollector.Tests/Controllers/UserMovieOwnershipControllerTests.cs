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

public class UserMovieOwnershipControllerTests
{
    private static readonly Guid TestUserId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private readonly Mock<IUserMovieOwnershipService> _mockOwnershipService;
    private readonly Mock<ILogger<UserMovieOwnershipController>> _mockLogger;

    public UserMovieOwnershipControllerTests()
    {
        _mockOwnershipService = new Mock<IUserMovieOwnershipService>();
        _mockLogger = new Mock<ILogger<UserMovieOwnershipController>>();
    }

    /// <summary>
    /// テスト用のコントローラを生成し、指定した oid クレームを設定します。
    /// </summary>
    private UserMovieOwnershipController CreateController(string? oid = "00000000-0000-0000-0000-000000000001")
    {
        var claims = new List<Claim>();
        if (oid != null)
        {
            claims.Add(new Claim("app_user_id", oid));
        }

        var identity = new ClaimsIdentity(claims, Microsoft.Extensions.Hosting.FirebaseHumanDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        var controller = new UserMovieOwnershipController(
            TestUserContext.Firebase,
            _mockOwnershipService.Object,
            _mockLogger.Object);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };

        return controller;
    }

    #region GetOwnershipAsync Tests

    [Fact]
    public async Task GetOwnershipAsync_WhenOwned_ReturnsOk()
    {
        // Arrange
        var movieId = 1L;
        var dto = new UserMovieOwnershipDto { UserId = TestUserId, MovieId = movieId, Memo = "テストメモ" };

        _mockOwnershipService
            .Setup(s => s.GetAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<UserMovieOwnershipDto?>(dto));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetOwnershipAsync(movieId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(dto);
    }

    [Fact]
    public async Task GetOwnershipAsync_WhenNotOwned_ReturnsNotFound()
    {
        // Arrange
        var movieId = 1L;

        _mockOwnershipService
            .Setup(s => s.GetAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<UserMovieOwnershipDto?>(value: null));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetOwnershipAsync(movieId);

        // Assert
        actionResult.Result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task GetOwnershipAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.GetOwnershipAsync(1L);

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task GetOwnershipAsync_WhenServiceFails_Returns500()
    {
        // Arrange
        var movieId = 1L;

        _mockOwnershipService
            .Setup(s => s.GetAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<UserMovieOwnershipDto?>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetOwnershipAsync(movieId);

        // Assert
        var statusResult = actionResult.Result.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(500);
    }

    #endregion

    #region UpsertOwnershipAsync Tests

    [Fact]
    public async Task UpsertOwnershipAsync_WhenSuccessful_ReturnsOk()
    {
        // Arrange
        var movieId = 1L;
        var memo = "テストメモ";
        var dto = new UpsertUserMovieOwnershipDto { Memo = memo };
        var resultDto = new UserMovieOwnershipDto { UserId = TestUserId, MovieId = movieId, Memo = memo };

        _mockOwnershipService
            .Setup(s => s.UpsertAsync(TestUserId, movieId, memo))
            .ReturnsAsync(new Result<UserMovieOwnershipDto>(resultDto));

        var controller = CreateController();

        // Act
        var actionResult = await controller.UpsertOwnershipAsync(movieId, dto);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(resultDto);
    }

    [Fact]
    public async Task UpsertOwnershipAsync_WhenMemoTooLong_ReturnsBadRequest()
    {
        // Arrange
        var dto = new UpsertUserMovieOwnershipDto { Memo = new string('a', 501) };
        var controller = CreateController();

        // Act
        var actionResult = await controller.UpsertOwnershipAsync(1L, dto);

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task UpsertOwnershipAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var dto = new UpsertUserMovieOwnershipDto { Memo = "メモ" };
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.UpsertOwnershipAsync(1L, dto);

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task UpsertOwnershipAsync_WhenMemoIsExactly300Chars_ReturnsOk()
    {
        // Arrange
        var movieId = 1L;
        var memo = new string('a', 300);
        var dto = new UpsertUserMovieOwnershipDto { Memo = memo };
        var resultDto = new UserMovieOwnershipDto { UserId = TestUserId, MovieId = movieId, Memo = memo };

        _mockOwnershipService
            .Setup(s => s.UpsertAsync(TestUserId, movieId, memo))
            .ReturnsAsync(new Result<UserMovieOwnershipDto>(resultDto));

        var controller = CreateController();

        // Act
        var actionResult = await controller.UpsertOwnershipAsync(movieId, dto);

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
    }

    #endregion

    #region DeleteOwnershipAsync Tests

    [Fact]
    public async Task DeleteOwnershipAsync_WhenSuccessful_ReturnsNoContent()
    {
        // Arrange
        var movieId = 1L;

        _mockOwnershipService
            .Setup(s => s.DeleteAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<bool>(true));

        var controller = CreateController();

        // Act
        var actionResult = await controller.DeleteOwnershipAsync(movieId);

        // Assert
        actionResult.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task DeleteOwnershipAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.DeleteOwnershipAsync(1L);

        // Assert
        actionResult.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task DeleteOwnershipAsync_WhenServiceFails_Returns500()
    {
        // Arrange
        var movieId = 1L;

        _mockOwnershipService
            .Setup(s => s.DeleteAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<bool>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.DeleteOwnershipAsync(movieId);

        // Assert
        var statusResult = actionResult.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(500);
    }

    #endregion
}
