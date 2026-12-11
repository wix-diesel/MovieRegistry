using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Moq;
using MovieRegistry.Catalog.API.Application.FileStorage;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieCollector.Tests.Services;

public class ImageServiceTests
{
    private readonly Mock<ILogger<ImageService>> _mockLogger;
    private readonly Mock<IPersonsRepository> _mockRepo;
    private readonly Mock<IMovieRepository> _mockMovieRepo;
    private readonly Mock<IMovieCacheService> _mockMovieCache;
    private readonly Mock<IFileStorageService> _mockStorage;
    private readonly ImageService _service;
    private readonly Mock<IImageUploadDispatcher> _dispatcher = new();

    public ImageServiceTests()
    {
        _mockLogger = new Mock<ILogger<ImageService>>();
        _mockRepo = new Mock<IPersonsRepository>();
        _mockMovieRepo = new Mock<IMovieRepository>();
        _mockMovieCache = new Mock<IMovieCacheService>();
        _mockStorage = new Mock<IFileStorageService>();

        _service = new ImageService(
            _mockLogger.Object,
            _mockRepo.Object,
            _mockMovieRepo.Object,
            _mockMovieCache.Object,
            _mockStorage.Object,
            _dispatcher.Object,
            new HttpContextAccessor());
    }

    /// <summary>API は画像をデコードせずに非同期ジョブを受け付ける。</summary>
    [Theory]
    [InlineData(false, "image/jpeg")]
    [InlineData(false, "image/png")]
    [InlineData(false, "image/webp")]
    [InlineData(false, "image/bmp")]
    [InlineData(true, "image/jpeg")]
    [InlineData(true, "image/png")]
    public async Task UploadStagesOriginalAndReturnsPending(bool movie, string contentType)
    {
        var image = new Image { Id = 42 };
        _mockRepo.Setup(r => r.CreatePersonImageAsync(1, ImageSource.LocalStorage)).ReturnsAsync(image);
        _mockMovieRepo.Setup(r => r.CreateMovieImageAsync(1, ImageSource.LocalStorage, null)).ReturnsAsync(image);
        _mockMovieRepo.Setup(r => r.GetExternalIdsByMovieIdAsync(1)).ReturnsAsync(new List<ExternalServiceId>());
        byte[]? staged = null;
        _dispatcher.Setup(d => d.StageAsync(It.IsAny<Stream>(), contentType, movie ? "movies" : "persons", 1, image, It.IsAny<CancellationToken>()))
            .Callback<Stream, string, string, long, Image, CancellationToken>((stream, _, _, _, _, _) =>
            {
                using var buffer = new MemoryStream(); stream.CopyTo(buffer); staged = buffer.ToArray();
            }).ReturnsAsync("https://storage.example.com/42.webp");
        var bytes = ImageUploadTestData.CreateBytes(contentType);
        var file = ImageUploadTestData.CreateFile(contentType, "../../untrusted.html", bytes);
        var result = movie ? await _service.SaveMovieImageFromFileAsync(1, file) : await _service.SaveFromFileAsync(1, file);
        Assert.True(result.IsSuccessful);
        Assert.Equal("Pending", result.Value.ProcessingStatus);
        Assert.Equal(bytes, staged);
        _mockStorage.Verify(s => s.UploadImageAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>原本の保存に失敗した場合は作成済み DB レコードを削除する。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StageFailureRollsBackRecord(bool movie)
    {
        var image = new Image { Id = 42 };
        _mockRepo.Setup(r => r.CreatePersonImageAsync(1, ImageSource.LocalStorage)).ReturnsAsync(image);
        _mockMovieRepo.Setup(r => r.CreateMovieImageAsync(1, ImageSource.LocalStorage, null)).ReturnsAsync(image);
        _dispatcher.Setup(d => d.StageAsync(It.IsAny<Stream>(), It.IsAny<string>(), It.IsAny<string>(), 1, image, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("保存失敗"));
        var file = ImageUploadTestData.CreateFile("image/png");
        var result = movie ? await _service.SaveMovieImageFromFileAsync(1, file) : await _service.SaveFromFileAsync(1, file);
        Assert.False(result.IsSuccessful);
        if (movie) _mockMovieRepo.Verify(r => r.DeleteImageByIdAsync(42), Times.Once);
        else _mockRepo.Verify(r => r.DeleteImageByIdAsync(42), Times.Once);
    }

    /// <summary>非対応 MIME の原本は DB への登録前に拒否する。</summary>
    [Theory]
    [InlineData("image/gif")]
    [InlineData("image/svg+xml")]
    [InlineData("text/html")]
    public async Task UnsupportedMimeDoesNotCreateRecord(string mime)
    {
        var result = await _service.SaveFromFileAsync(1, ImageUploadTestData.CreateFile(mime));
        Assert.IsType<ArgumentException>(result.Error);
        _mockRepo.Verify(r => r.CreatePersonImageAsync(It.IsAny<long>(), It.IsAny<ImageSource>()), Times.Never);
    }

    #region SaveMovieExternalUrlAsync - 映画への外部URL登録のテスト

    [Fact]
    public async Task SaveMovieExternalUrlAsync_ValidUrl_ReturnsImageDto()
    {
        // Arrange
        const long movieId = 1L;
        const long imageId = 7L;
        const string url = "https://image.tmdb.org/t/p/original/poster.jpg";

        var image = new Image { Id = imageId, MovieId = movieId, Source = ImageSource.External };
        _mockMovieRepo.Setup(r => r.CreateMovieImageAsync(movieId, ImageSource.External))
            .ReturnsAsync(image);
        _mockMovieRepo.Setup(r => r.UpdateImagePathAsync(imageId, url))
            .Returns(Task.CompletedTask);
        _mockMovieRepo.Setup(r => r.GetExternalIdsByMovieIdAsync(movieId))
            .ReturnsAsync(new List<ExternalServiceId>());

        // Act
        var result = await _service.SaveMovieExternalUrlAsync(movieId, url);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Id.Should().Be(imageId);
        result.Value.Path.Should().Be(url);
        result.Value.Source.Should().Be("External");
        _mockMovieCache.Verify(c => c.InvalidateAsync(movieId, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
    }

    [Theory]
    [InlineData("not-a-url")]
    [InlineData("")]
    public async Task SaveMovieExternalUrlAsync_InvalidUrl_ReturnsFailure(string url)
    {
        // Act
        var result = await _service.SaveMovieExternalUrlAsync(1L, url);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<ArgumentException>();
        _mockMovieRepo.Verify(r => r.CreateMovieImageAsync(It.IsAny<long>(), It.IsAny<ImageSource>()), Times.Never);
    }

    [Fact]
    public async Task SaveMovieExternalUrlAsync_WithDescription_PassesDescriptionThroughAndReturnsIt()
    {
        // Arrange: 種別（Description）を指定して登録した場合、その値が作成・応答の両方に反映される
        const long movieId = 1L;
        const long imageId = 7L;
        const string url = "https://image.tmdb.org/t/p/original/backdrop.jpg";
        const string description = "backdrop";

        var image = new Image { Id = imageId, MovieId = movieId, Source = ImageSource.External, Description = description };
        _mockMovieRepo.Setup(r => r.CreateMovieImageAsync(movieId, ImageSource.External, description))
            .ReturnsAsync(image);
        _mockMovieRepo.Setup(r => r.UpdateImagePathAsync(imageId, url))
            .Returns(Task.CompletedTask);
        _mockMovieRepo.Setup(r => r.GetExternalIdsByMovieIdAsync(movieId))
            .ReturnsAsync(new List<ExternalServiceId>());

        // Act
        var result = await _service.SaveMovieExternalUrlAsync(movieId, url, description);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Description.Should().Be(description);
        _mockMovieRepo.Verify(r => r.CreateMovieImageAsync(movieId, ImageSource.External, description), Times.Once);
    }

    #endregion

    #region UpdateMovieImageDescriptionAsync - 映画画像の種別更新のテスト

    [Fact]
    public async Task UpdateMovieImageDescriptionAsync_ImageLinkedToMovie_UpdatesAndReturnsImageDto()
    {
        // Arrange
        const long movieId = 1L;
        const long imageId = 5L;
        const string path = "https://storage.example.com/5.jpg";
        const string newDescription = "poster";

        var image = new Image { Id = imageId, MovieId = movieId, Path = path, Source = ImageSource.LocalStorage, Description = null };
        _mockMovieRepo.Setup(r => r.GetMovieImageByIdAsync(movieId, imageId))
            .ReturnsAsync(image);
        _mockMovieRepo.Setup(r => r.UpdateImageDescriptionAsync(imageId, newDescription))
            .Returns(Task.CompletedTask);
        _mockMovieRepo.Setup(r => r.GetExternalIdsByMovieIdAsync(movieId))
            .ReturnsAsync(new List<ExternalServiceId>());

        // Act
        var result = await _service.UpdateMovieImageDescriptionAsync(movieId, imageId, newDescription);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Id.Should().Be(imageId);
        result.Value.Description.Should().Be(newDescription);
        _mockMovieRepo.Verify(r => r.UpdateImageDescriptionAsync(imageId, newDescription), Times.Once);
        _mockMovieCache.Verify(c => c.InvalidateAsync(movieId, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
    }

    [Fact]
    public async Task UpdateMovieImageDescriptionAsync_ImageNotLinkedToMovie_ReturnsKeyNotFound()
    {
        // Arrange
        const long movieId = 1L;
        const long imageId = 404L;
        _mockMovieRepo.Setup(r => r.GetMovieImageByIdAsync(movieId, imageId))
            .ReturnsAsync((Image?)null);

        // Act
        var result = await _service.UpdateMovieImageDescriptionAsync(movieId, imageId, "poster");

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<KeyNotFoundException>();
        _mockMovieRepo.Verify(r => r.UpdateImageDescriptionAsync(It.IsAny<long>(), It.IsAny<string>()), Times.Never);
    }

    #endregion

    #region DeleteMovieImageAsync - 映画画像削除のテスト

    [Fact]
    public async Task DeleteMovieImageAsync_LocalStorageImage_DeletesDbRecordAndStorageFile()
    {
        // Arrange
        const long movieId = 1L;
        const long imageId = 5L;
        const string path = "https://storage.example.com/5.jpg";

        var image = new Image { Id = imageId, MovieId = movieId, Path = path, Source = ImageSource.LocalStorage };
        _mockMovieRepo.Setup(r => r.GetMovieImageByIdAsync(movieId, imageId))
            .ReturnsAsync(image);
        _mockMovieRepo.Setup(r => r.DeleteImageByIdAsync(imageId))
            .Returns(Task.CompletedTask);
        _mockStorage.Setup(s => s.DeleteImageAsync(path, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _mockMovieRepo.Setup(r => r.GetExternalIdsByMovieIdAsync(movieId))
            .ReturnsAsync(new List<ExternalServiceId>());

        // Act
        var result = await _service.DeleteMovieImageAsync(movieId, imageId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        _mockMovieRepo.Verify(r => r.DeleteImageByIdAsync(imageId), Times.Once);
        _mockStorage.Verify(s => s.DeleteImageAsync(path, It.IsAny<CancellationToken>()), Times.Once);
        _mockMovieCache.Verify(c => c.InvalidateAsync(movieId, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
    }

    [Fact]
    public async Task DeleteMovieImageAsync_ExternalImage_DoesNotTouchStorage()
    {
        // Arrange
        const long movieId = 1L;
        const long imageId = 6L;

        var image = new Image { Id = imageId, MovieId = movieId, Path = "https://example.com/img.jpg", Source = ImageSource.External };
        _mockMovieRepo.Setup(r => r.GetMovieImageByIdAsync(movieId, imageId))
            .ReturnsAsync(image);
        _mockMovieRepo.Setup(r => r.DeleteImageByIdAsync(imageId))
            .Returns(Task.CompletedTask);
        _mockMovieRepo.Setup(r => r.GetExternalIdsByMovieIdAsync(movieId))
            .ReturnsAsync(new List<ExternalServiceId>());

        // Act
        var result = await _service.DeleteMovieImageAsync(movieId, imageId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        _mockStorage.Verify(s => s.DeleteImageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DeleteMovieImageAsync_ImageNotLinkedToMovie_ReturnsKeyNotFound()
    {
        // Arrange
        const long movieId = 1L;
        const long imageId = 404L;
        _mockMovieRepo.Setup(r => r.GetMovieImageByIdAsync(movieId, imageId))
            .ReturnsAsync((Image?)null);

        // Act
        var result = await _service.DeleteMovieImageAsync(movieId, imageId);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<KeyNotFoundException>();
        _mockMovieRepo.Verify(r => r.DeleteImageByIdAsync(It.IsAny<long>()), Times.Never);
    }

    [Fact]
    public async Task DeleteMovieImageAsync_StorageDeleteFails_StillSucceeds()
    {
        // Arrange
        const long movieId = 1L;
        const long imageId = 8L;
        const string path = "https://storage.example.com/8.jpg";

        var image = new Image { Id = imageId, MovieId = movieId, Path = path, Source = ImageSource.LocalStorage };
        _mockMovieRepo.Setup(r => r.GetMovieImageByIdAsync(movieId, imageId))
            .ReturnsAsync(image);
        _mockMovieRepo.Setup(r => r.DeleteImageByIdAsync(imageId))
            .Returns(Task.CompletedTask);
        _mockStorage.Setup(s => s.DeleteImageAsync(path, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _mockMovieRepo.Setup(r => r.GetExternalIdsByMovieIdAsync(movieId))
            .ReturnsAsync(new List<ExternalServiceId>());

        // Act
        var result = await _service.DeleteMovieImageAsync(movieId, imageId);

        // Assert
        // DBレコードは削除済みのため、ストレージ削除失敗でも成功扱いとする
        result.IsSuccessful.Should().BeTrue();
    }

    #endregion

    private static IFormFile CreateMockFormFile(string contentType, string fileName) =>
        ImageUploadTestData.CreateFile(contentType, fileName);
}
