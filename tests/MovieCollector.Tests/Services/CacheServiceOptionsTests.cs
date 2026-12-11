using FluentAssertions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Domain.Entities;
using System.Text.Json;

namespace MovieCollector.Tests.Services;

public class CacheServiceOptionsTests
{
    private static IOptions<CacheOptions> CreateOptions(int minutes, string keyPrefix = "") =>
        Options.Create(new CacheOptions { AbsoluteExpirationMinutes = minutes, KeyPrefix = keyPrefix });

    private static (Mock<IDistributedCache> mock, Func<DistributedCacheEntryOptions?> getCaptured, Func<string?> getCapturedKey) CreateCacheMock()
    {
        DistributedCacheEntryOptions? captured = null;
        string? capturedKey = null;
        var mock = new Mock<IDistributedCache>();
        mock.Setup(c => c.SetAsync(
                It.IsAny<string>(),
                It.IsAny<byte[]>(),
                It.IsAny<DistributedCacheEntryOptions>(),
                It.IsAny<CancellationToken>()))
            .Callback<string, byte[], DistributedCacheEntryOptions, CancellationToken>(
                (key, _, opts, _) =>
                {
                    captured = opts;
                    capturedKey = key;
                })
            .Returns(Task.CompletedTask);
        return (mock, () => captured, () => capturedKey);
    }

    [Fact]
    public async Task MovieCacheService_UsesTtlFromOptions()
    {
        // Arrange
        var (cacheMock, getCaptured, _) = CreateCacheMock();
        var logger = new Mock<ILogger<MovieCacheService>>();
        const int expectedMinutes = 60;
        var service = new MovieCacheService(cacheMock.Object, logger.Object, CreateOptions(expectedMinutes));

        var dto = new MovieDetailDto { Id = 1, OriginalTitle = "Test", Title = "Test" };

        // Act
        await service.SetByIdAsync(1, dto);

        // Assert
        var capturedOptions = getCaptured();
        capturedOptions.Should().NotBeNull();
        capturedOptions!.AbsoluteExpirationRelativeToNow.Should().Be(TimeSpan.FromMinutes(expectedMinutes));
    }

    [Fact]
    public async Task PersonCacheService_UsesTtlFromOptions()
    {
        // Arrange
        var (cacheMock, getCaptured, _) = CreateCacheMock();
        var logger = new Mock<ILogger<PersonCacheService>>();
        const int expectedMinutes = 120;
        var service = new PersonCacheService(cacheMock.Object, logger.Object, CreateOptions(expectedMinutes));

        var dto = new PersonDetailDto { Id = 1, Name = "Test Person" };

        // Act
        await service.SetByIdAsync(1, dto);

        // Assert
        var capturedOptions = getCaptured();
        capturedOptions.Should().NotBeNull();
        capturedOptions!.AbsoluteExpirationRelativeToNow.Should().Be(TimeSpan.FromMinutes(expectedMinutes));
    }

    [Fact]
    public async Task MovieCacheService_DefaultTtlIs30Minutes()
    {
        // Arrange: CacheOptions のデフォルト値（AbsoluteExpirationMinutes = 30）を使用
        var (cacheMock, getCaptured, _) = CreateCacheMock();
        var logger = new Mock<ILogger<MovieCacheService>>();
        var service = new MovieCacheService(cacheMock.Object, logger.Object, Options.Create(new CacheOptions()));

        var dto = new MovieDetailDto { Id = 1, OriginalTitle = "Test", Title = "Test" };

        // Act
        await service.SetByIdAsync(1, dto);

        // Assert
        var capturedOptions = getCaptured();
        capturedOptions.Should().NotBeNull();
        capturedOptions!.AbsoluteExpirationRelativeToNow.Should().Be(TimeSpan.FromMinutes(30));
    }

    [Fact]
    public async Task PersonCacheService_DefaultTtlIs30Minutes()
    {
        // Arrange: CacheOptions のデフォルト値（AbsoluteExpirationMinutes = 30）を使用
        var (cacheMock, getCaptured, _) = CreateCacheMock();
        var logger = new Mock<ILogger<PersonCacheService>>();
        var service = new PersonCacheService(cacheMock.Object, logger.Object, Options.Create(new CacheOptions()));

        var dto = new PersonDetailDto { Id = 1, Name = "Test Person" };

        // Act
        await service.SetByIdAsync(1, dto);

        // Assert
        var capturedOptions = getCaptured();
        capturedOptions.Should().NotBeNull();
        capturedOptions!.AbsoluteExpirationRelativeToNow.Should().Be(TimeSpan.FromMinutes(30));
    }

    [Fact]
    public async Task MovieCacheService_WithKeyPrefix_UsesKeyPrefix()
    {
        // Arrange: デフォルト値と異なる KeyPrefix を明示的に設定
        var (cacheMock, _, getCapturedKey) = CreateCacheMock();
        var logger = new Mock<ILogger<MovieCacheService>>();
        var service = new MovieCacheService(cacheMock.Object, logger.Object, CreateOptions(30, "my-service"));

        var dto = new MovieDetailDto { Id = 42, OriginalTitle = "Test", Title = "Test" };

        // Act
        await service.SetByIdAsync(42, dto);

        // Assert: 設定した接頭辞がキャッシュキーに含まれる
        getCapturedKey().Should().Be("my-service:movie:id:42");
    }

    [Fact]
    public async Task MovieCacheService_WithoutKeyPrefix_UsesDefaultPrefix()
    {
        // Arrange: KeyPrefix を省略（空文字列）→ デフォルト値 "movie-collector" が使用される
        var (cacheMock, _, getCapturedKey) = CreateCacheMock();
        var logger = new Mock<ILogger<MovieCacheService>>();
        var service = new MovieCacheService(cacheMock.Object, logger.Object, CreateOptions(30));

        var dto = new MovieDetailDto { Id = 10, OriginalTitle = "Test", Title = "Test" };

        // Act
        await service.SetByIdAsync(10, dto);

        // Assert: 空文字の場合はデフォルト接頭辞 "movie-collector" が付与される
        getCapturedKey().Should().Be("movie-collector:movie:id:10");
    }

    [Fact]
    public async Task PersonCacheService_WithKeyPrefix_UsesKeyPrefix()
    {
        // Arrange: デフォルト値とは異なる KeyPrefix を設定
        var (cacheMock, _, getCapturedKey) = CreateCacheMock();
        var logger = new Mock<ILogger<PersonCacheService>>();
        var service = new PersonCacheService(cacheMock.Object, logger.Object, CreateOptions(30, "my-service"));

        var dto = new PersonDetailDto { Id = 7, Name = "Test Person" };

        // Act
        await service.SetByIdAsync(7, dto);

        // Assert: 指定した接頭辞がキャッシュキーに含まれる
        getCapturedKey().Should().Be("my-service:person:id:7");
    }

    [Fact]
    public async Task PersonCacheService_WithoutKeyPrefix_UsesDefaultPrefix()
    {
        // Arrange: KeyPrefix を省略（空文字列）→ デフォルト値 "movie-collector" が使用される
        var (cacheMock, _, getCapturedKey) = CreateCacheMock();
        var logger = new Mock<ILogger<PersonCacheService>>();
        var service = new PersonCacheService(cacheMock.Object, logger.Object, CreateOptions(30));

        var dto = new PersonDetailDto { Id = 5, Name = "Test Person" };

        // Act
        await service.SetByIdAsync(5, dto);

        // Assert: 空文字の場合はデフォルト接頭辞 "movie-collector" が付与される
        getCapturedKey().Should().Be("movie-collector:person:id:5");
    }

    // NormalizedKeyPrefix の正規化ロジックは CacheOptions で一元管理されているため、
    // ここでその動作を検証する

    [Theory]
    [InlineData("movie-collector", "movie-collector")]
    [InlineData("  movie-collector  ", "movie-collector")]
    [InlineData("movie-collector:", "movie-collector")]
    [InlineData("  movie-collector:  ", "movie-collector")]
    [InlineData("", "movie-collector")]
    [InlineData("   ", "movie-collector")]
    public void CacheOptions_NormalizedKeyPrefix_NormalizesValue(string input, string expected)
    {
        // Arrange
        var options = new CacheOptions { KeyPrefix = input };

        // Act & Assert: 正規化ロジックが CacheOptions に一元管理されていることを検証
        options.NormalizedKeyPrefix.Should().Be(expected);
    }

    [Fact]
    public async Task MovieCacheService_WithPaddedKeyPrefix_UsesNormalizedKey()
    {
        // Arrange: 前後に空白が含まれる KeyPrefix を設定（正規化が CacheOptions で行われることを確認）
        var (cacheMock, _, getCapturedKey) = CreateCacheMock();
        var logger = new Mock<ILogger<MovieCacheService>>();
        var service = new MovieCacheService(cacheMock.Object, logger.Object, CreateOptions(30, "  movie-collector:  "));

        var dto = new MovieDetailDto { Id = 1, OriginalTitle = "Test", Title = "Test" };

        // Act
        await service.SetByIdAsync(1, dto);

        // Assert: 正規化後の接頭辞でキーが生成される
        getCapturedKey().Should().Be("movie-collector:movie:id:1");
    }

    [Fact]
    public async Task PersonCacheService_WithPaddedKeyPrefix_UsesNormalizedKey()
    {
        // Arrange: 前後に空白が含まれる KeyPrefix を設定（正規化が CacheOptions で行われることを確認）
        var (cacheMock, _, getCapturedKey) = CreateCacheMock();
        var logger = new Mock<ILogger<PersonCacheService>>();
        var service = new PersonCacheService(cacheMock.Object, logger.Object, CreateOptions(30, "  movie-collector:  "));

        var dto = new PersonDetailDto { Id = 1, Name = "Test Person" };

        // Act
        await service.SetByIdAsync(1, dto);

        // Assert: 正規化後の接頭辞でキーが生成される
        getCapturedKey().Should().Be("movie-collector:person:id:1");
    }
}
