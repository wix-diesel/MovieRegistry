using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Infrastructures.Repository;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Services;
using MovieRegister.Tmdb;

namespace MovieRegister.Tests.Services;

/// <summary>
/// <see cref="MovieImportApplicationService"/> のインポートメソッドに関するユニットテスト。
/// </summary>
public class MovieImportApplicationServiceImportTests
{
    private readonly Mock<IMovieRegistrationOrchestrator> _mockOrchestrator;
    private readonly MovieImportApplicationService _service;

    public MovieImportApplicationServiceImportTests()
    {
        _mockOrchestrator = new Mock<IMovieRegistrationOrchestrator>();
        var mockTaskRepository = new Mock<IImportTaskRepository>();
        var mockQueue = new Mock<IMovieImportQueue>();
        var mockLogger = new Mock<ILogger<MovieImportApplicationService>>();
        _service = new MovieImportApplicationService(
            _mockOrchestrator.Object,
            mockTaskRepository.Object,
            mockQueue.Object,
            mockLogger.Object);
    }

    /// <summary>選んだ作品種別を ID 入力と CSV の全件へ適用します。</summary>
    [Theory]
    [InlineData(ExternalContentType.Movie)]
    [InlineData(ExternalContentType.Tv)]
    [InlineData(null)]
    public async Task Import_選択した作品種別を全件に適用する(ExternalContentType? contentType)
    {
        var captured = new List<ExternalMovieId>();
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.IsAny<ExternalMovieId>(), It.IsAny<CancellationToken>(), DuplicateHandlingMode.Update))
            .Callback<ExternalMovieId, CancellationToken, DuplicateHandlingMode>((id, _, _) => captured.Add(id))
            .ReturnsAsync(new RegisterMovieResult("作品", IsSkipped: false));

        var textResult = await _service.ImportFromPlainTextAsync("101,102\n103", ExternalProvider.Tmdb,
            DuplicateHandlingMode.Update, CancellationToken.None, contentType);
        textResult.Value.SuccessCount.Should().Be(3);
        captured.Should().HaveCount(3).And.OnlyContain(id => id.ContentType == (contentType ?? ExternalContentType.Movie));

        captured.Clear();
        var csvResult = await _service.ImportFromCsvTextAsync("TMDB ID,Type\n101,TV\n102,Movie\n103,",
            ExternalProvider.Tmdb, DuplicateHandlingMode.Update, CancellationToken.None, contentType);
        csvResult.Value.SuccessCount.Should().Be(3);
        var expected = contentType.HasValue
            ? new[] { contentType.Value, contentType.Value, contentType.Value }
            : new[] { ExternalContentType.Tv, ExternalContentType.Movie, ExternalContentType.Movie };
        captured.Select(id => id.ContentType).Should().Equal(expected);

        captured.Clear();
        using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("TMDB ID\n101\n102"));
        var streamResult = await _service.ImportFromCsvStreamAsync(stream, ExternalProvider.Tmdb,
            DuplicateHandlingMode.Update, CancellationToken.None, contentType);
        streamResult.Value.SuccessCount.Should().Be(2);
        captured.Should().HaveCount(2).And.OnlyContain(id => id.ContentType == (contentType ?? ExternalContentType.Movie));
    }

    /// <summary>TMDB に作品が存在しない場合は入力の確認を案内し、他の作品の登録を継続する。</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task ImportById_WhenTitleIsMissing_ReturnsInputGuidanceAndContinues(bool csv, int missingLine)
    {
        _mockOrchestrator
            .Setup(orchestrator => orchestrator.RegisterAsync(
                It.Is<ExternalMovieId>(id => id.ExternalId == "230"), It.IsAny<CancellationToken>(), DuplicateHandlingMode.Skip))
            .ThrowsAsync(new TmdbTitleNotFoundException(new HttpRequestException("内部の詳細", null, HttpStatusCode.NotFound)));
        _mockOrchestrator
            .Setup(orchestrator => orchestrator.RegisterAsync(
                It.Is<ExternalMovieId>(id => id.ExternalId == "550"), It.IsAny<CancellationToken>(), DuplicateHandlingMode.Skip))
            .ReturnsAsync(new RegisterMovieResult("Fight Club", IsSkipped: false, MovieId: 1));

        var result = csv
            ? await _service.ImportFromCsvTextAsync("TMDB ID\n230\n550", ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None)
            : await _service.ImportFromPlainTextAsync("230\n550", ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        result.IsSuccessful.Should().BeTrue();
        result.Value.SuccessCount.Should().Be(1);
        result.Value.FailureCount.Should().Be(1);
        result.Value.Results[0].Status.Should().Be(RegisterStatus.Failure);
        result.Value.Results[0].LineNumber.Should().Be(missingLine);
        result.Value.Results[0].ErrorMessage.Should().Be(
            "TMDB に該当する作品が見つかりません。作品 ID と登録対象（映画／ドラマ）を確認してください。");
        result.Value.Results[1].Status.Should().Be(RegisterStatus.Success);
    }

    #region ImportFromCsvTextAsync Tests

    /// <summary>
    /// 全行が成功した場合、全行 IsSuccess = true かつ映画タイトルが設定された結果リストが返ること。
    /// </summary>
    [Fact]
    public async Task ImportFromCsvTextAsync_AllSuccess_ReturnsSuccessResults()
    {
        // Arrange
        var csv = "TMDB ID\n550\n551";
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "550"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("Fight Club", IsSkipped: false, MovieId: 100));
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "551"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("The Matrix", IsSkipped: false, MovieId: 200));

        // Act
        var result = await _service.ImportFromCsvTextAsync(csv, ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var importResult = result.Value;
        importResult.SuccessCount.Should().Be(2);
        importResult.FailureCount.Should().Be(0);
        importResult.SkipCount.Should().Be(0);
        importResult.Results.Should().HaveCount(2);
        importResult.Results.Should().AllSatisfy(r => r.Status.Should().Be(RegisterStatus.Success));
        importResult.Results.Should().AllSatisfy(r => r.Status.Should().NotBe(RegisterStatus.Skipped));
        importResult.Results.Should().AllSatisfy(r => r.ErrorMessage.Should().BeNull());
        importResult.Results[0].LineNumber.Should().Be(2);
        importResult.Results[0].Title.Should().Be("Fight Club");
        importResult.Results[0].MovieId.Should().Be(100);
        importResult.Results[1].LineNumber.Should().Be(3);
        importResult.Results[1].Title.Should().Be("The Matrix");
        importResult.Results[1].MovieId.Should().Be(200);
    }

    /// <summary>
    /// 一部の行が失敗した場合、失敗行に IsSuccess = false と ErrorMessage が設定されること。
    /// </summary>
    [Fact]
    public async Task ImportFromCsvTextAsync_SomeFailures_ReturnsFailureResults()
    {
        // Arrange
        var csv = "TMDB ID\n550\n551\n552";
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "551"), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("登録エラー"));
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "550"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("Fight Club", IsSkipped: false));
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "552"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("Pulp Fiction", IsSkipped: false));

        // Act
        var result = await _service.ImportFromCsvTextAsync(csv, ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var importResult = result.Value;
        importResult.SuccessCount.Should().Be(2);
        importResult.FailureCount.Should().Be(1);
        importResult.SkipCount.Should().Be(0);
        importResult.Results.Should().HaveCount(3);
        importResult.Results[0].Status.Should().Be(RegisterStatus.Success);
        importResult.Results[0].LineNumber.Should().Be(2);
        importResult.Results[0].Title.Should().Be("Fight Club");
        importResult.Results[1].Status.Should().Be(RegisterStatus.Failure);
        importResult.Results[1].LineNumber.Should().Be(3);
        importResult.Results[1].Title.Should().BeNull();
        importResult.Results[1].ErrorMessage.Should().Be("作品の登録中にエラーが発生しました。詳細については管理者にお問い合わせください。");
        importResult.Results[2].Status.Should().Be(RegisterStatus.Success);
        importResult.Results[2].LineNumber.Should().Be(4);
        importResult.Results[2].Title.Should().Be("Pulp Fiction");
    }

    /// <summary>
    /// 既に登録済みの映画がある場合、IsSkipped = true かつ SkipCount が増加すること。
    /// </summary>
    [Fact]
    public async Task ImportFromCsvTextAsync_SomeSkipped_ReturnsSkipResults()
    {
        // Arrange
        var csv = "TMDB ID\n550\n551";
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "550"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("Fight Club", IsSkipped: false));
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "551"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("The Matrix", IsSkipped: true));

        // Act
        var result = await _service.ImportFromCsvTextAsync(csv, ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var importResult = result.Value;
        importResult.SuccessCount.Should().Be(1);
        importResult.FailureCount.Should().Be(0);
        importResult.SkipCount.Should().Be(1);
        importResult.Results.Should().HaveCount(2);
        importResult.Results[0].Status.Should().Be(RegisterStatus.Success);
        importResult.Results[0].Title.Should().Be("Fight Club");
        importResult.Results[1].Status.Should().Be(RegisterStatus.Skipped);
        importResult.Results[1].Title.Should().Be("The Matrix");
    }

    /// <summary>
    /// 必須列がない CSV の場合、空の結果リストが返ること。
    /// </summary>
    [Fact]
    public async Task ImportFromCsvTextAsync_MissingColumn_ReturnsEmptyResults()
    {
        // Arrange
        var csv = "Title\nFight Club";

        // Act
        var result = await _service.ImportFromCsvTextAsync(csv, ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var importResult = result.Value;
        importResult.SuccessCount.Should().Be(0);
        importResult.FailureCount.Should().Be(0);
        importResult.SkipCount.Should().Be(0);
        importResult.Results.Should().BeEmpty();
    }

    /// <summary>
    /// Type 列が TV の場合は TV として扱い、それ以外（映画・空）は映画として扱うこと。
    /// </summary>
    [Fact]
    public async Task ImportFromCsvTextAsync_WithTypeColumn_ResolvesContentTypePerRow()
    {
        // Arrange
        var csv = "TMDB ID,Type\n100,TV\n101,映画\n102,\n103";
        var capturedExternalMovieIds = new List<ExternalMovieId>();

        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.IsAny<ExternalMovieId>(), It.IsAny<CancellationToken>(), It.IsAny<DuplicateHandlingMode>()))
            .Callback<ExternalMovieId, CancellationToken, DuplicateHandlingMode>((externalMovieId, _, _) => capturedExternalMovieIds.Add(externalMovieId))
            .ReturnsAsync(new RegisterMovieResult("dummy", IsSkipped: false));

        // Act
        var result = await _service.ImportFromCsvTextAsync(csv, ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.SuccessCount.Should().Be(4);
        capturedExternalMovieIds.Should().HaveCount(4);
        capturedExternalMovieIds.Should().ContainSingle(e => e.ExternalId == "100" && e.ContentType == ExternalContentType.Tv);
        capturedExternalMovieIds.Should().ContainSingle(e => e.ExternalId == "101" && e.ContentType == ExternalContentType.Movie);
        capturedExternalMovieIds.Should().ContainSingle(e => e.ExternalId == "102" && e.ContentType == ExternalContentType.Movie);
        capturedExternalMovieIds.Should().ContainSingle(e => e.ExternalId == "103" && e.ContentType == ExternalContentType.Movie);
    }

    /// <summary>
    /// Type 列自体が存在しない場合は映画として扱うこと。
    /// </summary>
    [Fact]
    public async Task ImportFromCsvTextAsync_WithoutTypeColumn_DefaultsToMovie()
    {
        // Arrange
        var csv = "TMDB ID\n550";
        ExternalMovieId? capturedExternalMovieId = null;
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.IsAny<ExternalMovieId>(), It.IsAny<CancellationToken>(), It.IsAny<DuplicateHandlingMode>()))
            .Callback<ExternalMovieId, CancellationToken, DuplicateHandlingMode>((externalMovieId, _, _) => capturedExternalMovieId = externalMovieId)
            .ReturnsAsync(new RegisterMovieResult("Fight Club", IsSkipped: false));

        // Act
        var result = await _service.ImportFromCsvTextAsync(csv, ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        capturedExternalMovieId.Should().NotBeNull();
        capturedExternalMovieId!.ContentType.Should().Be(ExternalContentType.Movie);
    }

    #endregion

    #region ImportFromJsonAsync Tests

    /// <summary>
    /// 全映画が成功した場合、全件 IsSuccess = true の結果リストが返ること。
    /// </summary>
    [Fact]
    public async Task ImportFromJsonAsync_AllSuccess_ReturnsSuccessResults()
    {
        // Arrange
        var movies = new List<MovieImportDto>
        {
            new() { OriginalTitle = "Fight Club", Title = "ファイト・クラブ" },
            new() { OriginalTitle = "The Matrix", Title = "マトリックス" },
        };
        _mockOrchestrator
            .Setup(o => o.RegisterFromDtoAsync(
                It.Is<MovieImportDto>(m => m.OriginalTitle == "Fight Club"),
                It.IsAny<CancellationToken>(), DuplicateHandlingMode.Skip, It.IsAny<MovieImportMasterResolver>()))
            .ReturnsAsync(new RegisterMovieResult("Fight Club", IsSkipped: false, MovieId: 100));
        _mockOrchestrator
            .Setup(o => o.RegisterFromDtoAsync(
                It.Is<MovieImportDto>(m => m.OriginalTitle == "The Matrix"),
                It.IsAny<CancellationToken>(), DuplicateHandlingMode.Skip, It.IsAny<MovieImportMasterResolver>()))
            .ReturnsAsync(new RegisterMovieResult("The Matrix", IsSkipped: false, MovieId: 200));

        // Act
        var result = await _service.ImportFromJsonAsync(movies, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var importResult = result.Value;
        importResult.SuccessCount.Should().Be(2);
        importResult.FailureCount.Should().Be(0);
        importResult.SkipCount.Should().Be(0);
        importResult.Results.Should().HaveCount(2);
        importResult.Results[0].Status.Should().Be(RegisterStatus.Success);
        importResult.Results[0].Title.Should().Be("Fight Club");
        importResult.Results[0].LineNumber.Should().BeNull();
        importResult.Results[0].MovieId.Should().Be(100);
        importResult.Results[1].Status.Should().Be(RegisterStatus.Success);
        importResult.Results[1].Title.Should().Be("The Matrix");
        importResult.Results[1].MovieId.Should().Be(200);
    }

    /// <summary>
    /// 一部の映画が失敗した場合、失敗映画に IsSuccess = false と ErrorMessage が設定されること。
    /// </summary>
    [Fact]
    public async Task ImportFromJsonAsync_SomeFailures_ReturnsFailureResults()
    {
        // Arrange
        var movies = new List<MovieImportDto>
        {
            new() { OriginalTitle = "Fight Club", Title = "ファイト・クラブ" },
            new() { OriginalTitle = "The Matrix", Title = "マトリックス" },
        };
        _mockOrchestrator
            .Setup(o => o.RegisterFromDtoAsync(
                It.Is<MovieImportDto>(m => m.OriginalTitle == "The Matrix"),
                It.IsAny<CancellationToken>(), DuplicateHandlingMode.Skip, It.IsAny<MovieImportMasterResolver>()))
            .ThrowsAsync(new InvalidOperationException("既に登録済みです。"));
        _mockOrchestrator
            .Setup(o => o.RegisterFromDtoAsync(
                It.Is<MovieImportDto>(m => m.OriginalTitle != "The Matrix"),
                It.IsAny<CancellationToken>(), DuplicateHandlingMode.Skip, It.IsAny<MovieImportMasterResolver>()))
            .ReturnsAsync(new RegisterMovieResult("Fight Club", IsSkipped: false, MovieId: 100));

        // Act
        var result = await _service.ImportFromJsonAsync(movies, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var importResult = result.Value;
        importResult.SuccessCount.Should().Be(1);
        importResult.FailureCount.Should().Be(1);
        importResult.SkipCount.Should().Be(0);
        importResult.Results.Should().HaveCount(2);
        importResult.Results[0].Status.Should().Be(RegisterStatus.Success);
        importResult.Results[0].Title.Should().Be("Fight Club");
        importResult.Results[1].Title.Should().Be("The Matrix");
        importResult.Results[1].ErrorMessage.Should().Be("作品の登録中にエラーが発生しました。詳細については管理者にお問い合わせください。");
    }

    /// <summary>
    /// 既に登録済みの映画がある場合、IsSkipped = true かつ SkipCount が増加すること。
    /// </summary>
    [Fact]
    public async Task ImportFromJsonAsync_SomeSkipped_ReturnsSkipResults()
    {
        // Arrange
        var movies = new List<MovieImportDto>
        {
            new() { OriginalTitle = "Fight Club", Title = "ファイト・クラブ" },
            new() { OriginalTitle = "The Matrix", Title = "マトリックス" },
        };
        _mockOrchestrator
            .Setup(o => o.RegisterFromDtoAsync(
                It.Is<MovieImportDto>(m => m.OriginalTitle == "Fight Club"),
                It.IsAny<CancellationToken>(), DuplicateHandlingMode.Skip, It.IsAny<MovieImportMasterResolver>()))
            .ReturnsAsync(new RegisterMovieResult("Fight Club", IsSkipped: false, MovieId: 100));
        _mockOrchestrator
            .Setup(o => o.RegisterFromDtoAsync(
                It.Is<MovieImportDto>(m => m.OriginalTitle == "The Matrix"),
                It.IsAny<CancellationToken>(), DuplicateHandlingMode.Skip, It.IsAny<MovieImportMasterResolver>()))
            .ReturnsAsync(new RegisterMovieResult("The Matrix", IsSkipped: true));

        // Act
        var result = await _service.ImportFromJsonAsync(movies, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var importResult = result.Value;
        importResult.SuccessCount.Should().Be(1);
        importResult.FailureCount.Should().Be(0);
        importResult.SkipCount.Should().Be(1);
        importResult.Results.Should().HaveCount(2);
        importResult.Results[0].Status.Should().Be(RegisterStatus.Success);
        importResult.Results[0].Title.Should().Be("Fight Club");
        importResult.Results[1].Status.Should().Be(RegisterStatus.Skipped);
        importResult.Results[1].Title.Should().Be("The Matrix");
    }

    /// <summary>
    /// null 要素が含まれる場合、FailureCount が増加し IsSuccess = false の結果が追加されること。
    /// </summary>
    [Fact]
    public async Task ImportFromJsonAsync_NullElement_CountsAsFailureWithErrorMessage()
    {
        // Arrange
        // null を含むリストを C# の型システムを介して渡す
        var movies = new List<MovieImportDto?> { null, new() { OriginalTitle = "Fight Club", Title = "ファイト・クラブ" } };
        _mockOrchestrator
            .Setup(o => o.RegisterFromDtoAsync(It.IsAny<MovieImportDto>(), It.IsAny<CancellationToken>(), DuplicateHandlingMode.Skip, It.IsAny<MovieImportMasterResolver>()))
            .ReturnsAsync(new RegisterMovieResult("", IsSkipped: false, MovieId: 100));

        // Act
        var result = await _service.ImportFromJsonAsync(movies!, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var importResult = result.Value;
        importResult.SuccessCount.Should().Be(1);
        importResult.FailureCount.Should().Be(1);
        importResult.SkipCount.Should().Be(0);
        importResult.Results.Should().HaveCount(2);
        importResult.Results[0].Status.Should().Be(RegisterStatus.Failure);
        importResult.Results[0].ErrorMessage.Should().NotBeNullOrEmpty();
        importResult.Results[1].Status.Should().Be(RegisterStatus.Success);
        importResult.Results[1].Title.Should().Be("Fight Club");
    }

    /// <summary>
    /// OriginalTitle が空の映画の場合、Title をフォールバックとして使用すること。
    /// </summary>
    [Fact]
    public async Task ImportFromJsonAsync_EmptyOriginalTitle_UsesTitleAsFallback()
    {
        // Arrange
        var movies = new List<MovieImportDto>
        {
            new() { OriginalTitle = "", Title = "マトリックス" },
        };
        _mockOrchestrator
            .Setup(o => o.RegisterFromDtoAsync(It.IsAny<MovieImportDto>(), It.IsAny<CancellationToken>(), DuplicateHandlingMode.Skip, It.IsAny<MovieImportMasterResolver>()))
            .ReturnsAsync(new RegisterMovieResult("マトリックス", IsSkipped: false, MovieId: 100));

        // Act
        var result = await _service.ImportFromJsonAsync(movies, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Results[0].Title.Should().Be("マトリックス");
    }

    #endregion

    #region ImportFromPlainTextAsync Tests

    /// <summary>
    /// カンマ区切りの ID が全て成功した場合、全件 IsSuccess = true の結果リストが返ること。
    /// </summary>
    [Fact]
    public async Task ImportFromPlainTextAsync_CommaSeparated_AllSuccess_ReturnsSuccessResults()
    {
        // Arrange
        var text = "550,551";
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "550"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("Fight Club", IsSkipped: false, MovieId: 100));
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "551"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("The Matrix", IsSkipped: false, MovieId: 200));

        // Act
        var result = await _service.ImportFromPlainTextAsync(text, ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var importResult = result.Value;
        importResult.SuccessCount.Should().Be(2);
        importResult.FailureCount.Should().Be(0);
        importResult.SkipCount.Should().Be(0);
        importResult.Results.Should().HaveCount(2);
        importResult.Results.Should().AllSatisfy(r => r.Status.Should().Be(RegisterStatus.Success));
        importResult.Results[0].Title.Should().Be("Fight Club");
        importResult.Results[0].MovieId.Should().Be(100);
        importResult.Results[1].Title.Should().Be("The Matrix");
        importResult.Results[1].MovieId.Should().Be(200);
    }

    /// <summary>
    /// 改行区切りの ID が全て成功した場合、RegisterAsync が各 ID に対して呼び出されること。
    /// </summary>
    [Fact]
    public async Task ImportFromPlainTextAsync_NewlineSeparated_AllSuccess_ReturnsSuccessResults()
    {
        // Arrange
        var text = "550\n551\n552";
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.IsAny<ExternalMovieId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("Some Movie", IsSkipped: false));

        // Act
        var result = await _service.ImportFromPlainTextAsync(text, ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var importResult = result.Value;
        importResult.SuccessCount.Should().Be(3);
        importResult.FailureCount.Should().Be(0);
        importResult.SkipCount.Should().Be(0);
        _mockOrchestrator.Verify(
            o => o.RegisterAsync(It.IsAny<ExternalMovieId>(), It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }

    /// <summary>
    /// カンマと改行が混在するテキストから全 ID が正しく抽出されること。
    /// </summary>
    [Fact]
    public async Task ImportFromPlainTextAsync_MixedDelimiters_ExtractsAllIds()
    {
        // Arrange
        var text = "550,551\n552";
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.IsAny<ExternalMovieId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("Some Movie", IsSkipped: false));

        // Act
        var result = await _service.ImportFromPlainTextAsync(text, ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        _mockOrchestrator.Verify(
            o => o.RegisterAsync(It.IsAny<ExternalMovieId>(), It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }

    /// <summary>
    /// 一部の ID が失敗した場合、映画とドラマのどちらでも失敗した作品に共通の案内を返す。
    /// </summary>
    [Theory]
    [InlineData(ExternalContentType.Movie)]
    [InlineData(ExternalContentType.Tv)]
    public async Task ImportFromPlainTextAsync_SomeFailures_ReturnsFailureResults(ExternalContentType contentType)
    {
        // Arrange
        var text = "550,551,552";
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "550"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("Fight Club", IsSkipped: false));
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "551"), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("登録エラー"));
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "552"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("Pulp Fiction", IsSkipped: false));

        // Act
        var result = await _service.ImportFromPlainTextAsync(text, ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None, contentType);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var importResult = result.Value;
        importResult.SuccessCount.Should().Be(2);
        importResult.FailureCount.Should().Be(1);
        importResult.SkipCount.Should().Be(0);
        importResult.Results.Should().HaveCount(3);
        importResult.Results[0].Status.Should().Be(RegisterStatus.Success);
        importResult.Results[0].Title.Should().Be("Fight Club");
        importResult.Results[1].Status.Should().Be(RegisterStatus.Failure);
        importResult.Results[1].ErrorMessage.Should().Be("作品の登録中にエラーが発生しました。詳細については管理者にお問い合わせください。");
        importResult.Results[2].Status.Should().Be(RegisterStatus.Success);
        importResult.Results[2].Title.Should().Be("Pulp Fiction");
    }

    /// <summary>
    /// 既に登録済みの ID がある場合、IsSkipped = true かつ SkipCount が増加すること。
    /// </summary>
    [Fact]
    public async Task ImportFromPlainTextAsync_SomeSkipped_ReturnsSkipResults()
    {
        // Arrange
        var text = "550\n551";
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "550"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("Fight Club", IsSkipped: false));
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.Is<ExternalMovieId>(e => e.ExternalId == "551"), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("The Matrix", IsSkipped: true));

        // Act
        var result = await _service.ImportFromPlainTextAsync(text, ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var importResult = result.Value;
        importResult.SuccessCount.Should().Be(1);
        importResult.FailureCount.Should().Be(0);
        importResult.SkipCount.Should().Be(1);
        importResult.Results.Should().HaveCount(2);
        importResult.Results[0].Status.Should().Be(RegisterStatus.Success);
        importResult.Results[0].Title.Should().Be("Fight Club");
        importResult.Results[1].Status.Should().Be(RegisterStatus.Skipped);
        importResult.Results[1].Title.Should().Be("The Matrix");
    }

    /// <summary>
    /// 空要素や空白のみのエントリが除外されること。
    /// </summary>
    [Fact]
    public async Task ImportFromPlainTextAsync_EmptyEntries_AreIgnored()
    {
        // Arrange
        var text = "550,,\n\n551";
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.IsAny<ExternalMovieId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("Some Movie", IsSkipped: false));

        // Act
        var result = await _service.ImportFromPlainTextAsync(text, ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        // 空エントリを除いた 2 件のみ処理されること
        _mockOrchestrator.Verify(
            o => o.RegisterAsync(It.IsAny<ExternalMovieId>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    /// <summary>
    /// 各アイテムに 1 から始まる連番（ItemNumber）が LineNumber として設定されること。
    /// </summary>
    [Fact]
    public async Task ImportFromPlainTextAsync_SetsLineNumberAsItemIndex()
    {
        // Arrange
        var text = "550,551,552";
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.IsAny<ExternalMovieId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegisterMovieResult("Some Movie", IsSkipped: false));

        // Act
        var result = await _service.ImportFromPlainTextAsync(text, ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var importResult = result.Value;
        importResult.Results[0].LineNumber.Should().Be(1);
        importResult.Results[1].LineNumber.Should().Be(2);
        importResult.Results[2].LineNumber.Should().Be(3);
    }

    #endregion

    /// <summary>先頭データ、引用符内改行、空行、末尾の省略列を正しく処理します。</summary>
    [Fact]
    public async Task ImportFromCsvTextAsync_QuotedFieldsAndBlankLines_PreservesRecords()
    {
        var captured = new List<ExternalMovieId>();
        _mockOrchestrator
            .Setup(o => o.RegisterAsync(It.IsAny<ExternalMovieId>(), It.IsAny<CancellationToken>(), DuplicateHandlingMode.Skip))
            .Callback<ExternalMovieId, CancellationToken, DuplicateHandlingMode>((id, _, _) => captured.Add(id))
            .ReturnsAsync(new RegisterMovieResult("作品", IsSkipped: false));

        var result = await _service.ImportFromCsvTextAsync(
            "tmdb id,Title,Type\r\n550,\"前編,後編\",TV\r\n\r\n551,\"複数\r\n行\"",
            ExternalProvider.Tmdb, DuplicateHandlingMode.Skip, CancellationToken.None);

        result.IsSuccessful.Should().BeTrue();
        captured.Select(id => id.ExternalId).Should().Equal("550", "551");
        captured.Select(id => id.ContentType).Should().Equal(ExternalContentType.Tv, ExternalContentType.Movie);
        result.Value.Results.Select(item => item.LineNumber).Should().Equal(2, 4);
    }

    /// <summary>必須フィールドが欠けたデータ行を登録しません。</summary>
    [Fact]
    public async Task ImportFromCsvTextAsync_MissingRequiredField_ReturnsFailure()
    {
        var result = await _service.ImportFromCsvTextAsync(
            "Title,TMDB ID\n作品", ExternalProvider.Tmdb,
            DuplicateHandlingMode.Skip, CancellationToken.None);

        result.IsSuccessful.Should().BeFalse();
        _mockOrchestrator.Verify(o => o.RegisterAsync(
            It.IsAny<ExternalMovieId>(), It.IsAny<CancellationToken>(), It.IsAny<DuplicateHandlingMode>()), Times.Never);
    }

}
