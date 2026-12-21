using DotNext;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Moq;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Interfaces;
using UserManager.API.Application.Mappers;
using UserManager.API.Application.Services;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.Tests;

public class UserServiceTests
{
    private readonly Mock<ILogger<UserService>> _mockLogger;
    private readonly Mock<IUserRepository> _mockRepository;
    private readonly Mock<IThumbnailStorageService> _mockStorage;
    private readonly UserService _service;

    public UserServiceTests()
    {
        _mockLogger = new Mock<ILogger<UserService>>();
        _mockRepository = new Mock<IUserRepository>();
        _mockStorage = new Mock<IThumbnailStorageService>();
        var db = new UserDbContext(new DbContextOptions<UserDbContext>());
        var documents = new LocalDocumentAuthorization(new DocumentStatusService(db, new UserIdentityRepository(db)),
            new HttpContextAccessor(), new ConfigurationBuilder().Build());
        _service = new UserService(_mockLogger.Object, _mockRepository.Object, new UserMapper(), _mockStorage.Object, db, documents);
    }

    #region GetByIdAsync

    [Fact]
    public async Task GetByIdAsync_WhenUserExists_ReturnsUserDto()
    {
        // Arrange
        var userId = Guid.NewGuid();
        var user = new User
        {
            UserId = userId,
            EntraObjectId = Guid.NewGuid(),
            Email = "test@example.com",
            UserName = "テストユーザー"
        };
        _mockRepository.Setup(r => r.GetByIdAsync(userId)).ReturnsAsync(user);

        // Act
        var result = await _service.GetByIdAsync(userId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Should().NotBeNull();
        result.Value!.UserId.Should().Be(userId);
    }

    [Fact]
    public async Task GetByIdAsync_WhenUserNotFound_ReturnsNull()
    {
        // Arrange
        var userId = Guid.NewGuid();
        _mockRepository.Setup(r => r.GetByIdAsync(userId)).ReturnsAsync((User?)null);

        // Act
        var result = await _service.GetByIdAsync(userId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Should().BeNull();
    }

    #endregion
}
