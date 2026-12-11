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

public class UserDashboardControllerTests
{
    private static readonly Guid TestUserId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private readonly Mock<IUserDashboardService> _mockDashboardService;
    private readonly Mock<ILogger<UserDashboardController>> _mockLogger;

    public UserDashboardControllerTests()
    {
        _mockDashboardService = new Mock<IUserDashboardService>();
        _mockLogger = new Mock<ILogger<UserDashboardController>>();
    }

    /// <summary>
    /// テスト用のコントローラを生成し、指定した oid クレームを設定します。
    /// </summary>
    private UserDashboardController CreateController(string? oid = "00000000-0000-0000-0000-000000000001")
    {
        var claims = new List<Claim>();
        if (oid != null)
        {
            claims.Add(new Claim("app_user_id", oid));
        }

        var identity = new ClaimsIdentity(claims, Microsoft.Extensions.Hosting.FirebaseHumanDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        var controller = new UserDashboardController(
            TestUserContext.Firebase,
            _mockDashboardService.Object,
            _mockLogger.Object);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };

        return controller;
    }

    [Fact]
    public async Task GetStatsAsync_WhenSuccessful_ReturnsOk()
    {
        // Arrange
        var stats = new UserDashboardStatsDto
        {
            OwnedMovieCount = 142,
            WishlistCount = 28,
            ReviewCount = 85,
        };

        _mockDashboardService
            .Setup(s => s.GetStatsAsync(TestUserId))
            .ReturnsAsync(new Result<UserDashboardStatsDto>(stats));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetStatsAsync();

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(stats);
    }

    [Fact]
    public async Task GetStatsAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.GetStatsAsync();

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task GetStatsAsync_WhenServiceFails_Returns500()
    {
        // Arrange
        _mockDashboardService
            .Setup(s => s.GetStatsAsync(TestUserId))
            .ReturnsAsync(new Result<UserDashboardStatsDto>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.GetStatsAsync();

        // Assert
        var statusResult = actionResult.Result.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(500);
    }
}
