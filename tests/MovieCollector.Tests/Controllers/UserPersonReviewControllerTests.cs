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

public class UserPersonReviewControllerTests
{
    private static readonly Guid TestUserId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private readonly Mock<IUserPersonReviewService> _mockReviewService;
    private readonly Mock<ILogger<UserPersonReviewController>> _mockLogger;

    public UserPersonReviewControllerTests()
    {
        _mockReviewService = new Mock<IUserPersonReviewService>();
        _mockLogger = new Mock<ILogger<UserPersonReviewController>>();
    }

    /// <summary>
    /// テスト用のコントローラを生成し、指定した oid クレームを設定します。
    /// </summary>
    private UserPersonReviewController CreateController(string? oid = "00000000-0000-0000-0000-000000000001")
    {
        var claims = new List<Claim>();
        if (oid != null)
        {
            claims.Add(new Claim("app_user_id", oid));
        }

        var identity = new ClaimsIdentity(claims, Microsoft.Extensions.Hosting.FirebaseHumanDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        var controller = new UserPersonReviewController(
            TestUserContext.Firebase,
            _mockReviewService.Object,
            _mockLogger.Object);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };

        return controller;
    }

    #region GetReviewsByPersonIdsAsync Tests

    [Fact]
    public async Task GetReviewsByPersonIdsAsync_WhenPersonIdsEmpty_ReturnsEmptyDictionary()
    {
        // Arrange
        var controller = CreateController();

        // Act
        var actionResult = await controller.GetReviewsByPersonIdsAsync(new List<long>());

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var dict = okResult.Value.Should().BeOfType<Dictionary<long, int>>().Subject;
        dict.Should().BeEmpty();
    }

    [Fact]
    public async Task GetReviewsByPersonIdsAsync_WhenReviewsExist_ReturnsDictionary()
    {
        // Arrange
        var personIds = new List<long> { 1L, 2L, 3L };
        var expected = new Dictionary<long, int> { { 1L, 5 }, { 3L, 3 } };

        _mockReviewService
            .Setup(s => s.GetByPersonIdsAsync(TestUserId, personIds))
            .ReturnsAsync(new Result<Dictionary<long, int>>(expected));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetReviewsByPersonIdsAsync(personIds);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task GetReviewsByPersonIdsAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.GetReviewsByPersonIdsAsync(new List<long> { 1L });

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task GetReviewsByPersonIdsAsync_WhenServiceFails_Returns500()
    {
        // Arrange
        var personIds = new List<long> { 1L, 2L };

        _mockReviewService
            .Setup(s => s.GetByPersonIdsAsync(TestUserId, personIds))
            .ReturnsAsync(new Result<Dictionary<long, int>>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetReviewsByPersonIdsAsync(personIds);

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
        var personId = 1L;
        var dto = new UserPersonReviewDto { UserId = TestUserId, PersonId = personId, Rating = 3 };

        _mockReviewService
            .Setup(s => s.GetAsync(TestUserId, personId))
            .ReturnsAsync(new Result<UserPersonReviewDto?>(dto));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetReviewAsync(personId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(dto);
    }

    [Fact]
    public async Task GetReviewAsync_WhenReviewNotFound_ReturnsNotFound()
    {
        // Arrange
        var personId = 1L;

        _mockReviewService
            .Setup(s => s.GetAsync(TestUserId, personId))
            .ReturnsAsync(new Result<UserPersonReviewDto?>(value: null));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetReviewAsync(personId);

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
        var personId = 1L;

        _mockReviewService
            .Setup(s => s.GetAsync(TestUserId, personId))
            .ReturnsAsync(new Result<UserPersonReviewDto?>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetReviewAsync(personId);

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
        var personId = 1L;
        var rating = 3;
        var dto = new UpsertUserPersonReviewDto { Rating = rating };
        var resultDto = new UserPersonReviewDto { UserId = TestUserId, PersonId = personId, Rating = rating };

        _mockReviewService
            .Setup(s => s.UpsertAsync(TestUserId, personId, rating, null))
            .ReturnsAsync(new Result<UserPersonReviewDto>(resultDto));

        var controller = CreateController();

        // Act
        var actionResult = await controller.UpsertReviewAsync(personId, dto);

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
        var dto = new UpsertUserPersonReviewDto { Rating = invalidRating };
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
        var personId = 1L;
        var dto = new UpsertUserPersonReviewDto { Rating = validRating };
        var resultDto = new UserPersonReviewDto { UserId = TestUserId, PersonId = personId, Rating = validRating };

        _mockReviewService
            .Setup(s => s.UpsertAsync(TestUserId, personId, validRating, null))
            .ReturnsAsync(new Result<UserPersonReviewDto>(resultDto));

        var controller = CreateController();

        // Act
        var actionResult = await controller.UpsertReviewAsync(personId, dto);

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task UpsertReviewAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var dto = new UpsertUserPersonReviewDto { Rating = 3 };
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
        var personId = 1L;
        var rating = 3;

        _mockReviewService
            .Setup(s => s.UpsertAsync(TestUserId, personId, rating, null))
            .ReturnsAsync(new Result<UserPersonReviewDto>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.UpsertReviewAsync(personId, new UpsertUserPersonReviewDto { Rating = rating });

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
        var personId = 1L;

        _mockReviewService
            .Setup(s => s.DeleteAsync(TestUserId, personId))
            .ReturnsAsync(new Result<bool>(true));

        var controller = CreateController();

        // Act
        var actionResult = await controller.DeleteReviewAsync(personId);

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
        var personId = 1L;

        _mockReviewService
            .Setup(s => s.DeleteAsync(TestUserId, personId))
            .ReturnsAsync(new Result<bool>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.DeleteReviewAsync(personId);

        // Assert
        var statusResult = actionResult.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(500);
    }

    #endregion
}
