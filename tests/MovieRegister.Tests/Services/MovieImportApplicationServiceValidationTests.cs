using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Infrastructures.Repository;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Services;

namespace MovieRegister.Tests.Services;

/// <summary>
/// <see cref="MovieImportApplicationService"/> のバリデーションメソッドに関するユニットテスト。
/// </summary>
public class MovieImportApplicationServiceValidationTests
{
    private readonly MovieImportApplicationService _service;

    public MovieImportApplicationServiceValidationTests()
    {
        var mockOrchestrator = new Mock<IMovieRegistrationOrchestrator>();
        var mockTaskRepository = new Mock<IImportTaskRepository>();
        var mockQueue = new Mock<IMovieImportQueue>();
        var mockLogger = new Mock<ILogger<MovieImportApplicationService>>();
        _service = new MovieImportApplicationService(mockOrchestrator.Object, mockTaskRepository.Object, mockQueue.Object, mockLogger.Object);
    }

    #region ValidateCsvText Tests

    /// <summary>
    /// 'TMDB ID' 列が含まれる CSV の場合、true を返すこと。
    /// </summary>
    [Fact]
    public void ValidateCsvText_WithTmdbIdColumn_ReturnsTrue()
    {
        // Arrange
        var csv = "TMDB ID,Title\n550,Fight Club";

        // Act
        var result = _service.ValidateCsvText(csv);

        // Assert
        result.Should().BeTrue();
    }

    /// <summary>
    /// 'TMDB ID' 列が含まれない CSV の場合、false を返すこと。
    /// </summary>
    [Fact]
    public void ValidateCsvText_WithoutTmdbIdColumn_ReturnsFalse()
    {
        // Arrange
        var csv = "Title,Year\nFight Club,1999";

        // Act
        var result = _service.ValidateCsvText(csv);

        // Assert
        result.Should().BeFalse();
    }

    /// <summary>
    /// 空の CSV テキストの場合、false を返すこと。
    /// </summary>
    [Fact]
    public void ValidateCsvText_WithEmptyString_ReturnsFalse()
    {
        // Arrange
        var csv = "   ";

        // Act
        var result = _service.ValidateCsvText(csv);

        // Assert
        result.Should().BeFalse();
    }

    /// <summary>
    /// 列名が大文字小文字を問わず一致する場合、true を返すこと。
    /// </summary>
    [Fact]
    public void ValidateCsvText_WithLowercaseTmdbIdColumn_ReturnsTrue()
    {
        // Arrange
        var csv = "tmdb id,Title\n550,Fight Club";

        // Act
        var result = _service.ValidateCsvText(csv);

        // Assert
        result.Should().BeTrue();
    }

    #endregion

    #region ValidateJsonMovies Tests

    /// <summary>
    /// 1 件以上の映画データがある場合、true を返すこと。
    /// </summary>
    [Fact]
    public void ValidateJsonMovies_WithValidMovies_ReturnsTrue()
    {
        // Arrange
        var movies = new List<MovieImportDto>
        {
            new() { OriginalTitle = "Fight Club", Title = "ファイト・クラブ" }
        };

        // Act
        var result = _service.ValidateJsonMovies(movies);

        // Assert
        result.Should().BeTrue();
    }

    /// <summary>
    /// 空の映画リストの場合、false を返すこと。
    /// </summary>
    [Fact]
    public void ValidateJsonMovies_WithEmptyList_ReturnsFalse()
    {
        // Arrange
        var movies = new List<MovieImportDto>();

        // Act
        var result = _service.ValidateJsonMovies(movies);

        // Assert
        result.Should().BeFalse();
    }

    /// <summary>
    /// null の場合、false を返すこと。
    /// </summary>
    [Fact]
    public void ValidateJsonMovies_WithNull_ReturnsFalse()
    {
        // Act
        var result = _service.ValidateJsonMovies(null);

        // Assert
        result.Should().BeFalse();
    }

    #endregion

    /// <summary>データ行のないヘッダーと、不正な引用符を従来どおり判定します。</summary>
    [Theory]
    [InlineData("TMDB ID", true)]
    [InlineData("tmdb id,Title", true)]
    [InlineData("Title", false)]
    [InlineData("\"TMDB ID", false)]
    public void ValidateCsvText_HeaderOnlyOrMalformed_ReturnsExpected(string csv, bool expected)
    {
        _service.ValidateCsvText(csv).Should().Be(expected);
    }

}
