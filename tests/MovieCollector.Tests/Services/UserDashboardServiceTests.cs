using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Services;

namespace MovieCollector.Tests.Services;

public class UserDashboardServiceTests
{
    private static readonly Guid TestUserId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private readonly Mock<IUserMovieOwnershipRepository> _mockOwnershipRepository;
    private readonly Mock<IUserMovieWishlistRepository> _mockWishlistRepository;
    private readonly Mock<IUserMovieReviewRepository> _mockReviewRepository;
    private readonly UserDashboardService _service;

    public UserDashboardServiceTests()
    {
        _mockOwnershipRepository = new Mock<IUserMovieOwnershipRepository>();
        _mockWishlistRepository = new Mock<IUserMovieWishlistRepository>();
        _mockReviewRepository = new Mock<IUserMovieReviewRepository>();

        _service = new UserDashboardService(
            Mock.Of<ILogger<UserDashboardService>>(),
            _mockOwnershipRepository.Object,
            _mockWishlistRepository.Object,
            _mockReviewRepository.Object);
    }

    [Fact]
    public async Task GetStatsAsync_WhenSuccessful_ReturnsAggregatedCounts()
    {
        // Arrange
        _mockOwnershipRepository.Setup(r => r.CountByUserAsync(TestUserId)).ReturnsAsync(142);
        _mockWishlistRepository.Setup(r => r.CountByUserAsync(TestUserId)).ReturnsAsync(28);
        _mockReviewRepository.Setup(r => r.CountByUserAsync(TestUserId)).ReturnsAsync(85);

        // Act
        var result = await _service.GetStatsAsync(TestUserId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.OwnedMovieCount.Should().Be(142);
        result.Value.WishlistCount.Should().Be(28);
        result.Value.ReviewCount.Should().Be(85);
    }

    [Fact]
    public async Task GetStatsAsync_WhenNoData_ReturnsZeroCounts()
    {
        // Arrange
        _mockOwnershipRepository.Setup(r => r.CountByUserAsync(TestUserId)).ReturnsAsync(0);
        _mockWishlistRepository.Setup(r => r.CountByUserAsync(TestUserId)).ReturnsAsync(0);
        _mockReviewRepository.Setup(r => r.CountByUserAsync(TestUserId)).ReturnsAsync(0);

        // Act
        var result = await _service.GetStatsAsync(TestUserId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.OwnedMovieCount.Should().Be(0);
        result.Value.WishlistCount.Should().Be(0);
        result.Value.ReviewCount.Should().Be(0);
    }

    [Fact]
    public async Task GetStatsAsync_WhenRepositoryThrows_ReturnsFailure()
    {
        // Arrange
        _mockOwnershipRepository
            .Setup(r => r.CountByUserAsync(TestUserId))
            .ThrowsAsync(new Exception("DB error"));

        // Act
        var result = await _service.GetStatsAsync(TestUserId);

        // Assert
        result.IsSuccessful.Should().BeFalse();
    }
}
