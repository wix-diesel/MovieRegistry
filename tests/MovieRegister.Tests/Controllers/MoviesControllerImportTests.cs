using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using MovieCollector.Shared.Enums;
using DotNext;
using MovieRegistry.Import.API.Application.DTOs;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Controllers;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Services;
using System.Security.Claims;

namespace MovieRegister.Tests.Controllers;

/// <summary>
/// <see cref="MoviesController"/> のインポートエンドポイントに関するユニットテスト。
/// </summary>
public class MoviesControllerImportTests
{
    private readonly Mock<ILogger<MoviesController>> _mockLogger;
    private readonly Mock<IMovieImportApplicationService> _mockImportService;

    public MoviesControllerImportTests()
    {
        _mockLogger = new Mock<ILogger<MoviesController>>();
        _mockImportService = new Mock<IMovieImportApplicationService>();
    }

    /// <summary>
    /// テスト用のコントローラを生成し、指定したクレームを設定します。
    /// </summary>
    private MoviesController CreateController(Guid? oid = null, IEnumerable<Claim>? additionalClaims = null)
    {
        var claims = new List<Claim>();
        if (oid != Guid.Empty)
        {
            claims.Add(new Claim("app_user_id", (oid ?? Guid.NewGuid()).ToString()));
            claims.Add(new Claim("claims_version", "1"));
        }

        if (additionalClaims is not null)
            claims.AddRange(additionalClaims);

        var identity = new ClaimsIdentity(claims, Microsoft.Extensions.Hosting.FirebaseHumanDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        var controller = new MoviesController(
            _mockLogger.Object,
            _mockImportService.Object);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };

        return controller;
    }

    /// <summary>ID 入力・CSV テキスト・CSV ファイルで選択した種別を引き継ぎます。</summary>
    [Theory]
    [InlineData("text", ExternalContentType.Movie)]
    [InlineData("text", ExternalContentType.Tv)]
    [InlineData("csv-text", ExternalContentType.Movie)]
    [InlineData("csv-text", ExternalContentType.Tv)]
    [InlineData("csv-file", ExternalContentType.Movie)]
    [InlineData("csv-file", ExternalContentType.Tv)]
    public async Task Import_選んだ作品種別をサービスへ渡す(string input, ExternalContentType contentType)
    {
        var userId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var requester = new ImportTaskRequester(ImportTaskActorKind.Human, AppUserId: userId, ClaimsVersion: 1);
        _mockImportService.Setup(s => s.ValidateCsvText(It.IsAny<string>())).Returns(true);
        _mockImportService.Setup(s => s.EnqueueCsvImportAsync(It.IsAny<string>(), ExternalProvider.Tmdb,
            requester, DuplicateHandlingMode.Update, It.IsAny<CancellationToken>(), contentType))
            .ReturnsAsync(Result.FromValue(taskId));
        _mockImportService.Setup(s => s.EnqueuePlainTextImportAsync("1399", ExternalProvider.Tmdb,
            requester, DuplicateHandlingMode.Update, It.IsAny<CancellationToken>(), contentType))
            .ReturnsAsync(Result.FromValue(taskId));
        var controller = CreateController(userId);
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("TMDB ID\n1399"));
        var file = new FormFile(stream, 0, stream.Length, "file", "titles.csv");

        var result = input switch
        {
            "text" => await controller.ImportText(new PlainTextImportRequest { Text = "1399" },
                ExternalProvider.Tmdb, CancellationToken.None, DuplicateHandlingMode.Update, contentType),
            "csv-text" => await controller.ImportCsvText(new CsvImportRequest { Csv = "TMDB ID\n1399" },
                ExternalProvider.Tmdb, CancellationToken.None, DuplicateHandlingMode.Update, contentType),
            _ => await controller.ImportCsvFile(file, ExternalProvider.Tmdb, CancellationToken.None,
                DuplicateHandlingMode.Update, contentType),
        };

        result.Should().BeOfType<AcceptedResult>();
        if (input == "text")
            _mockImportService.Verify(s => s.EnqueuePlainTextImportAsync("1399", ExternalProvider.Tmdb,
                requester, DuplicateHandlingMode.Update, It.IsAny<CancellationToken>(), contentType), Times.Once);
        else
            _mockImportService.Verify(s => s.EnqueueCsvImportAsync("TMDB ID\n1399", ExternalProvider.Tmdb,
                requester, DuplicateHandlingMode.Update, It.IsAny<CancellationToken>(), contentType), Times.Once);
    }

    /// <summary>不正な作品種別ではジョブを作成しません。</summary>
    [Theory]
    [InlineData("text")]
    [InlineData("csv-text")]
    [InlineData("csv-file")]
    public async Task Import_不正な作品種別を拒否する(string input)
    {
        var controller = CreateController();
        var invalid = (ExternalContentType)999;
        var result = input switch
        {
            "text" => await controller.ImportText(new PlainTextImportRequest { Text = "1399" },
                ExternalProvider.Tmdb, CancellationToken.None, contentType: invalid),
            "csv-text" => await controller.ImportCsvText(new CsvImportRequest { Csv = "TMDB ID\n1399" },
                ExternalProvider.Tmdb, CancellationToken.None, contentType: invalid),
            _ => await controller.ImportCsvFile(null!, ExternalProvider.Tmdb, CancellationToken.None, contentType: invalid),
        };
        result.Should().BeOfType<BadRequestObjectResult>();
        _mockImportService.Invocations.Should().BeEmpty();
    }

    #region ImportJson Tests

    /// <summary>
    /// 有効な JSON データが渡された場合、202 Accepted とタスク ID が返ること。
    /// </summary>
    [Fact]
    public async Task ImportJson_WithValidMovies_Returns202WithTaskId()
    {
        // Arrange
        var movies = new List<MovieImportDto>
        {
            new() { OriginalTitle = "Test Movie", Title = "テスト映画" }
        };
        var expectedTaskId = Guid.NewGuid();

        _mockImportService
            .Setup(s => s.ValidateJsonMovies(It.IsAny<IEnumerable<MovieImportDto>>()))
            .Returns(true);

        _mockImportService
            .Setup(s => s.EnqueueJsonImportAsync(It.IsAny<IEnumerable<MovieImportDto>>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.FromValue(expectedTaskId));

        var controller = CreateController();

        // Act
        var result = await controller.ImportJson(movies, CancellationToken.None);

        // Assert
        var acceptedResult = result.Should().BeOfType<AcceptedResult>().Subject;
        acceptedResult.Value.Should().NotBeNull();
        _mockImportService.Verify(s => s.EnqueueJsonImportAsync(It.IsAny<IEnumerable<MovieImportDto>>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// バリデーションに失敗した場合、400 BadRequest が返ること。
    /// </summary>
    [Fact]
    public async Task ImportJson_WithInvalidMovies_Returns400()
    {
        // Arrange
        var movies = new List<MovieImportDto>();

        _mockImportService
            .Setup(s => s.ValidateJsonMovies(It.IsAny<IEnumerable<MovieImportDto>>()))
            .Returns(false);

        var controller = CreateController();

        // Act
        var result = await controller.ImportJson(movies, CancellationToken.None);

        // Assert
        result.Should().BeOfType<BadRequestObjectResult>();
        _mockImportService.Verify(s => s.EnqueueJsonImportAsync(It.IsAny<IEnumerable<MovieImportDto>>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// エンキューが失敗した場合、500 Internal Server Error が返ること。
    /// </summary>
    [Fact]
    public async Task ImportJson_WhenEnqueueFails_Returns500()
    {
        // Arrange
        var movies = new List<MovieImportDto>
        {
            new() { OriginalTitle = "Test Movie", Title = "テスト映画" }
        };

        _mockImportService
            .Setup(s => s.ValidateJsonMovies(It.IsAny<IEnumerable<MovieImportDto>>()))
            .Returns(true);

        _mockImportService
            .Setup(s => s.EnqueueJsonImportAsync(It.IsAny<IEnumerable<MovieImportDto>>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.FromException<Guid>(new InvalidOperationException("DB 書き込みエラー")));

        var controller = CreateController();

        // Act
        var result = await controller.ImportJson(movies, CancellationToken.None);

        // Assert
        var statusResult = result.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
    }

    #endregion

    #region ImportCsvText Tests

    /// <summary>
    /// 有効な CSV テキストが渡された場合、202 Accepted とタスク ID が返ること。
    /// </summary>
    [Fact]
    public async Task ImportCsvText_WithValidCsv_Returns202WithTaskId()
    {
        // Arrange
        var request = new CsvImportRequest { Csv = "TMDB ID\n550\n551" };
        var provider = ExternalProvider.Tmdb;
        var expectedTaskId = Guid.NewGuid();

        _mockImportService
            .Setup(s => s.ValidateCsvText(It.IsAny<string>()))
            .Returns(true);

        _mockImportService
            .Setup(s => s.EnqueueCsvImportAsync(It.IsAny<string>(), It.IsAny<ExternalProvider>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.FromValue(expectedTaskId));

        var controller = CreateController();

        // Act
        var result = await controller.ImportCsvText(request, provider, CancellationToken.None);

        // Assert
        var acceptedResult = result.Should().BeOfType<AcceptedResult>().Subject;
        acceptedResult.Value.Should().NotBeNull();
        _mockImportService.Verify(s => s.EnqueueCsvImportAsync(It.IsAny<string>(), It.IsAny<ExternalProvider>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// CSV テキストが空の場合、400 BadRequest が返ること。
    /// </summary>
    [Fact]
    public async Task ImportCsvText_WithEmptyCsv_Returns400()
    {
        // Arrange
        var request = new CsvImportRequest { Csv = "   " };
        var controller = CreateController();

        // Act
        var result = await controller.ImportCsvText(request, ExternalProvider.Tmdb, CancellationToken.None);

        // Assert
        result.Should().BeOfType<BadRequestObjectResult>();
        _mockImportService.Verify(s => s.EnqueueCsvImportAsync(It.IsAny<string>(), It.IsAny<ExternalProvider>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// 必須列がない CSV の場合、400 BadRequest が返ること。
    /// </summary>
    [Fact]
    public async Task ImportCsvText_WithCsvMissingRequiredColumn_Returns400()
    {
        // Arrange
        var request = new CsvImportRequest { Csv = "Title,Year\nTest,2023" };

        _mockImportService
            .Setup(s => s.ValidateCsvText(It.IsAny<string>()))
            .Returns(false);

        var controller = CreateController();

        // Act
        var result = await controller.ImportCsvText(request, ExternalProvider.Tmdb, CancellationToken.None);

        // Assert
        result.Should().BeOfType<BadRequestObjectResult>();
        _mockImportService.Verify(s => s.EnqueueCsvImportAsync(It.IsAny<string>(), It.IsAny<ExternalProvider>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// エンキューが失敗した場合、500 Internal Server Error が返ること。
    /// </summary>
    [Fact]
    public async Task ImportCsvText_WhenEnqueueFails_Returns500()
    {
        // Arrange
        var request = new CsvImportRequest { Csv = "TMDB ID\n550" };

        _mockImportService
            .Setup(s => s.ValidateCsvText(It.IsAny<string>()))
            .Returns(true);

        _mockImportService
            .Setup(s => s.EnqueueCsvImportAsync(It.IsAny<string>(), It.IsAny<ExternalProvider>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.FromException<Guid>(new InvalidOperationException("DB 書き込みエラー")));

        var controller = CreateController();

        // Act
        var result = await controller.ImportCsvText(request, ExternalProvider.Tmdb, CancellationToken.None);

        // Assert
        var statusResult = result.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
    }

    #endregion

    #region ImportText Tests

    /// <summary>
    /// 有効な平文テキストが渡された場合、202 Accepted とタスク ID が返ること。
    /// </summary>
    [Fact]
    public async Task ImportText_WithValidText_Returns202WithTaskId()
    {
        // Arrange
        var request = new PlainTextImportRequest { Text = "550,551\n552" };
        var provider = ExternalProvider.Tmdb;
        var expectedTaskId = Guid.NewGuid();

        _mockImportService
            .Setup(s => s.EnqueuePlainTextImportAsync(It.IsAny<string>(), It.IsAny<ExternalProvider>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.FromValue(expectedTaskId));

        var controller = CreateController();

        // Act
        var result = await controller.ImportText(request, provider, CancellationToken.None);

        // Assert
        var acceptedResult = result.Should().BeOfType<AcceptedResult>().Subject;
        acceptedResult.Value.Should().NotBeNull();
        _mockImportService.Verify(s => s.EnqueuePlainTextImportAsync(It.IsAny<string>(), It.IsAny<ExternalProvider>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// テキストが空の場合、400 BadRequest が返ること。
    /// </summary>
    [Fact]
    public async Task ImportText_WithEmptyText_Returns400()
    {
        // Arrange
        var request = new PlainTextImportRequest { Text = "   " };
        var controller = CreateController();

        // Act
        var result = await controller.ImportText(request, ExternalProvider.Tmdb, CancellationToken.None);

        // Assert
        result.Should().BeOfType<BadRequestObjectResult>();
        _mockImportService.Verify(s => s.EnqueuePlainTextImportAsync(It.IsAny<string>(), It.IsAny<ExternalProvider>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// エンキューが失敗した場合、500 Internal Server Error が返ること。
    /// </summary>
    [Fact]
    public async Task ImportText_WhenEnqueueFails_Returns500()
    {
        // Arrange
        var request = new PlainTextImportRequest { Text = "550,551" };

        _mockImportService
            .Setup(s => s.EnqueuePlainTextImportAsync(It.IsAny<string>(), It.IsAny<ExternalProvider>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.FromException<Guid>(new InvalidOperationException("DB 書き込みエラー")));

        var controller = CreateController();

        // Act
        var result = await controller.ImportText(request, ExternalProvider.Tmdb, CancellationToken.None);

        // Assert
        var statusResult = result.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
    }

    #endregion

    #region ImportCsvFile Tests

    /// <summary>
    /// ファイルが指定されていない場合、400 BadRequest が返ること。
    /// </summary>
    [Fact]
    public async Task ImportCsvFile_WithNoFile_Returns400()
    {
        // Arrange
        var controller = CreateController();

        // Act
        var result = await controller.ImportCsvFile(null!, ExternalProvider.Tmdb, CancellationToken.None);

        // Assert
        result.Should().BeOfType<BadRequestObjectResult>();
        _mockImportService.Verify(s => s.EnqueueCsvImportAsync(It.IsAny<string>(), It.IsAny<ExternalProvider>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    #endregion

    #region ImportJsonFile Tests

    /// <summary>
    /// ファイルが指定されていない場合、400 BadRequest が返ること。
    /// </summary>
    [Fact]
    public async Task ImportJsonFile_WithNoFile_Returns400()
    {
        // Arrange
        var controller = CreateController();

        // Act
        var result = await controller.ImportJsonFile(null!, CancellationToken.None);

        // Assert
        result.Should().BeOfType<BadRequestObjectResult>();
        _mockImportService.Verify(s => s.EnqueueJsonImportAsync(It.IsAny<IEnumerable<MovieImportDto>>(), It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    #endregion

    #region User ID 伝播テスト

    /// <summary>メールや subject しかない旧トークンから依頼者 ID を生成しません。</summary>
    [Fact]
    public async Task ImportJson_WithoutOid_DoesNotEnqueue()
    {
        var controller = CreateController(oid: Guid.Empty, additionalClaims:
            [new("email", "writer@example.test"), new("sub", "fixture"), new("claims_version", "1")]);
        var movies = new[] { new MovieImportDto { Title = "テスト映画" } };
        _mockImportService.Setup(s => s.ValidateJsonMovies(It.IsAny<IEnumerable<MovieImportDto>>()))
            .Returns(true);

        var response = await controller.ImportJson(movies, CancellationToken.None);

        Assert.IsType<ForbidResult>(response);
        _mockImportService.Verify(s => s.EnqueueJsonImportAsync(It.IsAny<IEnumerable<MovieImportDto>>(),
            It.IsAny<ImportTaskRequester>(), It.IsAny<DuplicateHandlingMode>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    #endregion
}
