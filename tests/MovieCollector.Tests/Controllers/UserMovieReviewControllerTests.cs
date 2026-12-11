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

public class UserMovieReviewControllerTests
{
    private static readonly Guid TestUserId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private readonly Mock<IUserMovieReviewService> _mockReviewService;
    private readonly Mock<ILogger<UserMovieReviewController>> _mockLogger;

    public UserMovieReviewControllerTests()
    {
        _mockReviewService = new Mock<IUserMovieReviewService>();
        _mockLogger = new Mock<ILogger<UserMovieReviewController>>();
    }

    /// <summary>
    /// テスト用のコントローラを生成し、指定した oid クレームを設定します。
    /// </summary>
    private UserMovieReviewController CreateController(string? oid = "00000000-0000-0000-0000-000000000001")
    {
        var claims = new List<Claim>();
        if (oid != null)
        {
            claims.Add(new Claim("app_user_id", oid));
        }

        var identity = new ClaimsIdentity(claims, Microsoft.Extensions.Hosting.FirebaseHumanDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        var controller = new UserMovieReviewController(
            TestUserContext.Firebase,
            _mockReviewService.Object,
            _mockLogger.Object);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };

        return controller;
    }

    #region GetReviewsByMovieIdsAsync Tests

    [Fact]
    public async Task GetReviewsByMovieIdsAsync_WhenMovieIdsEmpty_ReturnsEmptyDictionary()
    {
        // Arrange
        var controller = CreateController();

        // Act
        var actionResult = await controller.GetReviewsByMovieIdsAsync(new List<long>());

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var dict = okResult.Value.Should().BeOfType<Dictionary<long, int>>().Subject;
        dict.Should().BeEmpty();
    }

    [Fact]
    public async Task GetReviewsByMovieIdsAsync_WhenReviewsExist_ReturnsDictionary()
    {
        // Arrange
        var movieIds = new List<long> { 1L, 2L, 3L };
        var expected = new Dictionary<long, int> { { 1L, 4 }, { 3L, 2 } };

        _mockReviewService
            .Setup(s => s.GetByMovieIdsAsync(TestUserId, movieIds))
            .ReturnsAsync(new Result<Dictionary<long, int>>(expected));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetReviewsByMovieIdsAsync(movieIds);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task GetReviewsByMovieIdsAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.GetReviewsByMovieIdsAsync(new List<long> { 1L });

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task GetReviewsByMovieIdsAsync_WhenServiceFails_Returns500()
    {
        // Arrange
        var movieIds = new List<long> { 1L, 2L };

        _mockReviewService
            .Setup(s => s.GetByMovieIdsAsync(TestUserId, movieIds))
            .ReturnsAsync(new Result<Dictionary<long, int>>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetReviewsByMovieIdsAsync(movieIds);

        // Assert
        var statusResult = actionResult.Result.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(500);
    }

    #endregion

    #region GetReviewAsync Tests

    [Fact]
    public async Task GetReviewAsync_WhenReviewExists_ReturnsOk()
    {
        // Arrange
        var movieId = 1L;
        var dto = new UserMovieReviewDto { UserId = TestUserId, MovieId = movieId, Rating = 4 };

        _mockReviewService
            .Setup(s => s.GetAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<UserMovieReviewDto?>(dto));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetReviewAsync(movieId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(dto);
    }

    [Fact]
    public async Task GetReviewAsync_WhenReviewNotFound_ReturnsNotFound()
    {
        // Arrange
        var movieId = 1L;

        _mockReviewService
            .Setup(s => s.GetAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<UserMovieReviewDto?>(value: null));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetReviewAsync(movieId);

        // Assert
        actionResult.Result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task GetReviewAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.GetReviewAsync(1L);

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task GetReviewAsync_WhenServiceFails_Returns500()
    {
        // Arrange
        var movieId = 1L;

        _mockReviewService
            .Setup(s => s.GetAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<UserMovieReviewDto?>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetReviewAsync(movieId);

        // Assert
        var statusResult = actionResult.Result.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(500);
    }

    #endregion

    #region UpsertReviewAsync Tests

    [Fact]
    public async Task UpsertReviewAsync_WhenSuccessful_ReturnsOk()
    {
        // Arrange
        var movieId = 1L;
        var rating = 4;
        var dto = new UpsertUserMovieReviewDto { Rating = rating };
        var resultDto = new UserMovieReviewDto { UserId = TestUserId, MovieId = movieId, Rating = rating };

        _mockReviewService
            .Setup(s => s.UpsertAsync(TestUserId, movieId, rating))
            .ReturnsAsync(new Result<UserMovieReviewDto>(resultDto));

        var controller = CreateController();

        // Act
        var actionResult = await controller.UpsertReviewAsync(movieId, dto);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(resultDto);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    [InlineData(-1)]
    public async Task UpsertReviewAsync_WhenRatingOutOfRange_ReturnsBadRequest(int invalidRating)
    {
        // Arrange
        var dto = new UpsertUserMovieReviewDto { Rating = invalidRating };
        var controller = CreateController();

        // Act
        var actionResult = await controller.UpsertReviewAsync(1L, dto);

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(10)]
    public async Task UpsertReviewAsync_WhenRatingInRange_ReturnsOk(int validRating)
    {
        // Arrange
        var movieId = 1L;
        var dto = new UpsertUserMovieReviewDto { Rating = validRating };
        var resultDto = new UserMovieReviewDto { UserId = TestUserId, MovieId = movieId, Rating = validRating };

        _mockReviewService
            .Setup(s => s.UpsertAsync(TestUserId, movieId, validRating))
            .ReturnsAsync(new Result<UserMovieReviewDto>(resultDto));

        var controller = CreateController();

        // Act
        var actionResult = await controller.UpsertReviewAsync(movieId, dto);

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task UpsertReviewAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var dto = new UpsertUserMovieReviewDto { Rating = 3 };
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.UpsertReviewAsync(1L, dto);

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task UpsertReviewAsync_WhenServiceFails_Returns500()
    {
        // Arrange
        var movieId = 1L;
        var rating = 3;

        _mockReviewService
            .Setup(s => s.UpsertAsync(TestUserId, movieId, rating))
            .ReturnsAsync(new Result<UserMovieReviewDto>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.UpsertReviewAsync(movieId, new UpsertUserMovieReviewDto { Rating = rating });

        // Assert
        var statusResult = actionResult.Result.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(500);
    }

    #endregion

    #region DeleteReviewAsync Tests

    [Fact]
    public async Task DeleteReviewAsync_WhenSuccessful_ReturnsNoContent()
    {
        // Arrange
        var movieId = 1L;

        _mockReviewService
            .Setup(s => s.DeleteAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<bool>(true));

        var controller = CreateController();

        // Act
        var actionResult = await controller.DeleteReviewAsync(movieId);

        // Assert
        actionResult.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task DeleteReviewAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.DeleteReviewAsync(1L);

        // Assert
        actionResult.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task DeleteReviewAsync_WhenServiceFails_Returns500()
    {
        // Arrange
        var movieId = 1L;

        _mockReviewService
            .Setup(s => s.DeleteAsync(TestUserId, movieId))
            .ReturnsAsync(new Result<bool>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.DeleteReviewAsync(movieId);

        // Assert
        var statusResult = actionResult.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(500);
    }

    #endregion
}
