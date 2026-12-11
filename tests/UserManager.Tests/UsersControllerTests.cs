using DotNext;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using System.Security.Claims;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Interfaces;
using UserManager.API.Controllers;

namespace UserManager.Tests;

public class UsersControllerTests
{
    private readonly Mock<IUserService> _mockUserService;
    private readonly Mock<ILogger<UsersController>> _mockLogger;
    private readonly Mock<IThumbnailStorageService> _mockStorage;

    public UsersControllerTests()
    {
        _mockUserService = new Mock<IUserService>();
        _mockLogger = new Mock<ILogger<UsersController>>();
        _mockStorage = new Mock<IThumbnailStorageService>();
    }

    /// <summary>
    /// 指定した OID クレームでコントローラを生成します。
    /// </summary>
    private UsersController CreateController(string? oid = "00000000-0000-0000-0000-000000000001")
    {
        var claims = new List<Claim>();
        if (oid != null)
        {
            claims.Add(new Claim("oid", oid));
            claims.Add(new Claim("preferred_username", "test@example.com"));
        }

        var identity = new ClaimsIdentity(claims, "TestAuth");
        var principal = new ClaimsPrincipal(identity);
        var controller = new UsersController(_mockUserService.Object, _mockStorage.Object, _mockLogger.Object);
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };
        return controller;
    }

    private static Guid DefaultUserId => new("00000000-0000-0000-0000-000000000001");

    [Fact]
    public async Task UpdateCurrentUserAsync_WhenUserNameIsEmpty_ReturnsBadRequest()
    {
        // Arrange
        var dto = new UserUpdateDto { UserName = "", Email = "test@example.com" };
        var controller = CreateController();

        // Act
        var result = await controller.UpdateCurrentUserAsync(dto);

        // Assert
        result.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task UpdateCurrentUserAsync_WhenEmailIsEmpty_ReturnsBadRequest()
    {
        // Arrange
        var dto = new UserUpdateDto { UserName = "ユーザー名", Email = "" };
        var controller = CreateController();

        // Act
        var result = await controller.UpdateCurrentUserAsync(dto);

        // Assert
        result.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    private static IFormFile CreateFormFile(byte[] content, string fileName = "test.jpg", string contentType = "image/jpeg", long? length = null)
    {
        var stream = new MemoryStream(content);
        var formFile = new Mock<IFormFile>();
        formFile.Setup(f => f.FileName).Returns(fileName);
        formFile.Setup(f => f.ContentType).Returns(contentType);
        formFile.Setup(f => f.Length).Returns(length ?? content.Length);
        formFile.Setup(f => f.OpenReadStream()).Returns(stream);
        return formFile.Object;
    }

    // JPEG マジックバイト先頭を含む最小バイト列
    private static byte[] JpegBytes => [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01];

    [Fact]
    public async Task UploadThumbnailAsync_WhenNoFile_ReturnsBadRequest()
    {
        // Arrange
        var controller = CreateController();

        // Act
        var result = await controller.UploadThumbnailAsync(null);

        // Assert
        result.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task UploadThumbnailAsync_WhenUnsupportedFormat_ReturnsBadRequest()
    {
        // Arrange
        // GIF マジックバイト
        var gifBytes = new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00 };
        var file = CreateFormFile(gifBytes, "test.gif", "image/gif");
        var controller = CreateController();

        // Act
        var result = await controller.UploadThumbnailAsync(file);

        // Assert
        result.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task GetThumbnailAsync_WhenThumbnailExists_ReturnsFileStream()
    {
        // Arrange
        var userId = DefaultUserId;
        var user = new UserDto { UserId = userId, ThumbnailUrl = $"/api/v1/users/{userId}/thumbnail?v=1" };
        _mockUserService
            .Setup(s => s.GetByIdAsync(userId))
            .ReturnsAsync(new Result<UserDto?>(user));

        var imageBytes = JpegBytes;
        var imageStream = new MemoryStream(imageBytes);
        _mockStorage
            .Setup(s => s.DownloadAsync($"thumbnails/{userId}", It.IsAny<CancellationToken>()))
            .ReturnsAsync(((Stream, string)?)(imageStream, "image/jpeg"));

        var controller = CreateController();

        // Act
        var result = await controller.GetThumbnailAsync(userId);

        // Assert
        var fileResult = result.Result.Should().BeOfType<FileStreamResult>().Subject;
        fileResult.ContentType.Should().Be("image/jpeg");
    }

    [Fact]
    public async Task GetThumbnailAsync_WhenUserNotFound_ReturnsNotFound()
    {
        // Arrange
        var userId = DefaultUserId;
        _mockUserService
            .Setup(s => s.GetByIdAsync(userId))
            .ReturnsAsync(new Result<UserDto?>(value: null));

        var controller = CreateController();

        // Act
        var result = await controller.GetThumbnailAsync(userId);

        // Assert
        result.Result.Should().BeOfType<NotFoundResult>();
    }

    [Fact]
    public async Task GetThumbnailAsync_WhenThumbnailNotRegistered_ReturnsNotFound()
    {
        // Arrange
        var userId = DefaultUserId;
        // ThumbnailUrl が null = サムネイル未登録
        var user = new UserDto { UserId = userId, ThumbnailUrl = null };
        _mockUserService
            .Setup(s => s.GetByIdAsync(userId))
            .ReturnsAsync(new Result<UserDto?>(user));

        var controller = CreateController();

        // Act
        var result = await controller.GetThumbnailAsync(userId);

        // Assert
        result.Result.Should().BeOfType<NotFoundResult>();
    }

}
