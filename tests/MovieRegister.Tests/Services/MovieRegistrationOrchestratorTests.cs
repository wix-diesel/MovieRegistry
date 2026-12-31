using System.Collections.Concurrent;
using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Moq.Protected;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using MovieRegister.Domain;
using MovieRegister.MovieRegisterApi;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Options;
using MovieRegister.Services;
using MovieRegister.Tmdb;

namespace MovieRegister.Tests.Services;

public class MovieRegistrationOrchestratorTests
{
    private readonly Mock<IExternalMovieDataProvider> _mockProvider;
    private readonly Mock<IMovieRegisterApiClient> _mockApiClient;
    private readonly Mock<IImageDownloader> _mockImageDownloader;
    private readonly Mock<ILogger<MovieRegistrationOrchestrator>> _mockLogger;
    private readonly MovieRegistrationOrchestrator _orchestrator;

    private static readonly ExternalMovieId TmdbMovieId = new(ExternalProvider.Tmdb, "550");

    public MovieRegistrationOrchestratorTests()
    {
        _mockProvider = new Mock<IExternalMovieDataProvider>();
        _mockProvider.Setup(p => p.Provider).Returns(ExternalProvider.Tmdb);

        _mockApiClient = new Mock<IMovieRegisterApiClient>();
        _mockImageDownloader = new Mock<IImageDownloader>();
        _mockLogger = new Mock<ILogger<MovieRegistrationOrchestrator>>();

        _orchestrator = CreateOrchestrator(ImageRegistrationMode.ExternalUrl);

        // Default: no duplicates, empty results for all lookups
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((MovieDetailDto?)null);
        _mockApiClient.Setup(c => c.SearchMoviesByTitleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockApiClient.Setup(c => c.GetGenresAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<GenreDto>());
        _mockApiClient.Setup(c => c.GetSeriesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SeriesDto>());
        _mockApiClient.Setup(c => c.GetProductionCompaniesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ProductionCompanyDto>());
        _mockApiClient.Setup(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MovieDetailDto { Id = 1, Title = "Test Movie" });
    }

    /// <summary>
    /// 指定した画像登録モードでオーケストレーターを生成する。
    /// </summary>
    private MovieRegistrationOrchestrator CreateOrchestrator(ImageRegistrationMode mode)
    {
        return new MovieRegistrationOrchestrator(
            new[] { _mockProvider.Object },
            _mockApiClient.Object,
            _mockImageDownloader.Object,
            Microsoft.Extensions.Options.Options.Create(new ImageRegistrationOptions { Mode = mode }),
            _mockLogger.Object);
    }

    private static MovieAggregate CreateMovieAggregate(
        string originalTitle = "Test Movie",
        string localizedTitle = "テスト映画",
        DateOnly? releasedDate = null,
        string tmdbExternalId = "550",
        IEnumerable<PersonMetadata>? persons = null,
        int? runtime = null)
    {
        var externalIds = new List<ExternalIdMetadata>
        {
            new(ExternalProvider.Tmdb, tmdbExternalId, null)
        };

        var movie = new MovieMetadata(
            OriginalTitle: originalTitle,
            LocalizedTitle: localizedTitle,
            Overview: "Overview",
            ReleasedDate: releasedDate ?? new DateOnly(2000, 1, 1),
            Countries: Array.Empty<CountryMetadata>(),
            Languages: Array.Empty<LanguageMetadata>(),
            Genres: Array.Empty<GenreMetadata>(),
            Credits: Array.Empty<MovieCreditMetadata>(),
            SeriesName: null,
            SeriesPosterPath: null,
            Images: Array.Empty<ImageMetadata>(),
            ExternalIds: externalIds,
            ProductionCompanies: Array.Empty<ProductionCompanyMetadata>(),
            Runtime: runtime);

        return new MovieAggregate(movie, persons?.ToArray() ?? Array.Empty<PersonMetadata>());
    }

    /// <summary>北アイルランドの国コードを含む作品を登録できる。</summary>
    [Fact]
    public async Task RegisterAsync_WhenCountryIsNorthernIreland_PreservesCountryCode()
    {
        var aggregate = CreateMovieAggregate();
        aggregate = aggregate with { Movie = aggregate.Movie with { Countries = [new CountryMetadata("XI", "Northern Ireland")] } };
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>(), It.IsAny<ExternalContentType>()))
            .ReturnsAsync(aggregate);
        MovieCreateDto? created = null;
        _mockApiClient.Setup(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()))
            .Callback<MovieCreateDto, CancellationToken>((movie, _) => created = movie)
            .ReturnsAsync(new MovieDetailDto { Id = 1, Title = "Test Movie" });

        await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        created.Should().NotBeNull();
        created!.Countries.Should().ContainSingle().Which.Should().Be(CountryCode.XI);
    }

    /// <summary>通常登録と放送予定経由で同じクレジット、画像、あらすじ、外部 ID を登録する。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegisterTmdbMovie_ReusesPersonIdsAndOnlyEnrichesNewPeople(bool forBroadcast)
    {
        var paths = new ConcurrentQueue<string>();
        var handler = new Mock<HttpMessageHandler>();
        handler.Protected().Setup<Task<HttpResponseMessage>>("SendAsync",
            ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync((HttpRequestMessage request, CancellationToken _) =>
            {
                var path = request.RequestUri!.AbsolutePath;
                paths.Enqueue(path);
                var body = path switch
                {
                    "/3/movie/550" when request.RequestUri.Query.Contains("language=en-US", StringComparison.Ordinal) =>
                        """{"overview":"English overview"}""",
                    "/3/movie/550" => """
                        {"id":550,"original_title":"Test Movie","title":"テスト映画","credits":{
                          "cast":[{"id":10,"character":"Lead"},{"id":20},{"id":30}],
                          "crew":[{"id":10,"job":"Director"}]
                        },"images":{"posters":[{"file_path":"/poster.jpg"}]},"external_ids":{"imdb_id":"tt0137523"}}
                        """,
                    "/3/person/20" => """{"id":20,"name":"旧データの人物"}""",
                    "/3/person/30" => """{"id":30,"name":"新規人物"}""",
                    "/3/person/30/translations" => """{"translations":[{"iso_3166_1":"US","data":{"name":"New Person"}}]}""",
                    _ => throw new InvalidOperationException($"想定外の TMDB リクエストです。{path}")
                };
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
            });
        using var http = new HttpClient(handler.Object) { BaseAddress = new Uri("https://tmdb.example.test/3/") };
        var options = Microsoft.Extensions.Options.Options.Create(new TmdbOptions());
        var provider = new TmdbMovieDataProvider(new TmdbApiClient(http, options, NullLogger<TmdbApiClient>.Instance),
            options, NullLogger<TmdbMovieDataProvider>.Instance);
        var orchestrator = new MovieRegistrationOrchestrator([provider], _mockApiClient.Object, _mockImageDownloader.Object,
            Microsoft.Extensions.Options.Options.Create(new ImageRegistrationOptions()), _mockLogger.Object);

        _mockApiClient.Setup(client => client.GetPersonIdsByTmdbIdsAsync(It.IsAny<IEnumerable<string>>(), CancellationToken.None))
            .ReturnsAsync(new Dictionary<string, long> { ["10"] = 100 });
        _mockApiClient.Setup(client => client.FindPersonIdWithoutTmdbIdAsync("旧データの人物", CancellationToken.None))
            .ReturnsAsync(200L);
        _mockApiClient.Setup(client => client.FindPersonIdWithoutTmdbIdAsync("新規人物", CancellationToken.None))
            .ReturnsAsync((long?)null);
        _mockApiClient.Setup(client => client.CreatePersonsAsync(It.IsAny<IEnumerable<PersonRegisterDto>>(), CancellationToken.None))
            .ReturnsAsync([new PersonDetailDto { Id = 300, Name = "新規人物" }]);

        MovieCreateDto? saved = null;
        _mockApiClient.Setup(client => client.CreateMovieAsync(It.IsAny<MovieCreateDto>(), CancellationToken.None))
            .Callback<MovieCreateDto, CancellationToken>((movie, _) => saved = movie)
            .ReturnsAsync(new MovieDetailDto { Id = 1 });
        _mockApiClient.Setup(client => client.CreateBroadcastMovieAsync(It.IsAny<MovieCreateDto>(), CancellationToken.None))
            .Callback<MovieCreateDto, CancellationToken>((movie, _) => saved = movie)
            .ReturnsAsync(new MovieDetailDto { Id = 1 });
        if (forBroadcast)
        {
            var result = await orchestrator.RegisterBroadcastMovieAsync(TmdbMovieId, CancellationToken.None);
            Assert.True(result.IsSuccessful);
            Assert.Equal(1, result.Value.MovieId);
        }
        else
            await orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        Assert.Equal<string>(["/3/movie/550", "/3/movie/550", "/3/person/20", "/3/person/30", "/3/person/30/translations"], paths.Order(StringComparer.Ordinal));
        _mockApiClient.Verify(client => client.GetPersonIdsByTmdbIdsAsync(
            It.Is<IEnumerable<string>>(ids => ids.SequenceEqual(new[] { "10", "20", "30" })), CancellationToken.None), Times.Once);
        _mockApiClient.Verify(client => client.FindPersonIdWithoutTmdbIdAsync(It.IsAny<string>(), CancellationToken.None), Times.Exactly(2));
        _mockApiClient.Verify(client => client.SearchPersonAsync(It.IsAny<string>(), CancellationToken.None), Times.Never);
        _mockApiClient.Verify(client => client.CreatePersonsAsync(It.Is<IEnumerable<PersonRegisterDto>>(items =>
            items.Count() == 1 && items.Single().EnglishName == "New Person" &&
            items.Single().ExternalIds.Single().ExternalId == "30"), CancellationToken.None), Times.Once);
        _mockApiClient.Verify(client => client.CreateMovieAsync(It.IsAny<MovieCreateDto>(), CancellationToken.None), forBroadcast ? Times.Never() : Times.Once());
        _mockApiClient.Verify(client => client.CreateBroadcastMovieAsync(It.IsAny<MovieCreateDto>(), CancellationToken.None), forBroadcast ? Times.Once() : Times.Never());
        Assert.NotNull(saved);
        Assert.Equal([100L, 200L, 300L], saved.Credits.Cast.Select(credit => credit.PersonId));
        Assert.Equal(100, Assert.Single(saved.Credits.Crew).PersonId);
        Assert.Equal("https://image.tmdb.org/t/p/original/poster.jpg", Assert.Single(saved.Images).Path);
        Assert.Equal("English overview", saved.Overview);
        Assert.Contains(saved.ExternalIds, id => id.Provider == ExternalProvider.Imdb && id.ExternalId == "tt0137523");
    }

    /// <summary>放送予定経由で登録に失敗した理由を結果に保持する。</summary>
    [Fact]
    public async Task RegisterBroadcastMovieReturnsRegistrationFailure()
    {
        var ct = CancellationToken.None;
        var failure = new HttpRequestException("TMDB に接続できません。");
        _mockProvider.Setup(provider => provider.GetMovieAsync(TmdbMovieId.ExternalId, ct, TmdbMovieId.ContentType))
            .ThrowsAsync(failure);

        var result = await _orchestrator.RegisterBroadcastMovieAsync(TmdbMovieId, ct);

        Assert.False(result.IsSuccessful);
        Assert.Same(failure, result.Error);
    }

    /// <summary>呼び出し元が要求したキャンセルをジョブに伝播する。</summary>
    [Fact]
    public async Task RegisterBroadcastMoviePropagatesRequestedCancellation()
    {
        var ct = new CancellationToken(canceled: true);
        _mockProvider.Setup(provider => provider.GetMovieAsync(TmdbMovieId.ExternalId, ct, TmdbMovieId.ContentType))
            .ThrowsAsync(new OperationCanceledException(ct));

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _orchestrator.RegisterBroadcastMovieAsync(TmdbMovieId, ct));

        Assert.Equal(ct, error.CancellationToken);
    }

    #region Person bulk registration

    [Fact]
    public async Task RegisterAsync_WhenMultiplePersonsNeedRegistration_UsesBulkCreation()
    {
        // Arrange
        var person1Key = new PersonKey(ExternalProvider.Tmdb, "actor1");
        var person2Key = new PersonKey(ExternalProvider.Tmdb, "actor2");
        var persons = new[]
        {
            new PersonMetadata(person1Key, "Actor One", null, null, null, null, null, Array.Empty<ImageMetadata>(), Array.Empty<ExternalIdMetadata>()),
            new PersonMetadata(person2Key, "Actor Two", null, null, null, null, null, Array.Empty<ImageMetadata>(), Array.Empty<ExternalIdMetadata>()),
        };
        var aggregate = CreateMovieAggregate(persons: persons);
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);

        _mockApiClient.Setup(c => c.SearchPersonAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PersonSummaryDto?)null);
        _mockApiClient.Setup(c => c.CreatePersonsAsync(It.IsAny<IEnumerable<PersonRegisterDto>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PersonDetailDto>
            {
                new() { Id = 10, Name = "Actor One" },
                new() { Id = 20, Name = "Actor Two" }
            });

        // Act
        await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(
            c => c.CreatePersonsAsync(It.Is<IEnumerable<PersonRegisterDto>>(dtos => dtos.Count() == 2), It.IsAny<CancellationToken>()),
            Times.Once);
        _mockApiClient.Verify(
            c => c.CreatePersonAsync(It.IsAny<PersonRegisterDto>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task RegisterAsync_WhenSomePersonsAlreadyExist_OnlyCreatesNewPersons()
    {
        // Arrange
        var person1Key = new PersonKey(ExternalProvider.Tmdb, "actor1");
        var person2Key = new PersonKey(ExternalProvider.Tmdb, "actor2");
        var persons = new[]
        {
            new PersonMetadata(person1Key, "Actor One", null, null, null, null, null, Array.Empty<ImageMetadata>(), Array.Empty<ExternalIdMetadata>()),
            new PersonMetadata(person2Key, "Actor Two", null, null, null, null, null, Array.Empty<ImageMetadata>(), Array.Empty<ExternalIdMetadata>()),
        };
        var aggregate = CreateMovieAggregate(persons: persons);
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);

        _mockApiClient.Setup(c => c.SearchPersonAsync("Actor One", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PersonSummaryDto { Id = 10, Name = "Actor One" });
        _mockApiClient.Setup(c => c.SearchPersonAsync("Actor Two", It.IsAny<CancellationToken>()))
            .ReturnsAsync((PersonSummaryDto?)null);
        _mockApiClient.Setup(c => c.CreatePersonsAsync(It.IsAny<IEnumerable<PersonRegisterDto>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PersonDetailDto>
            {
                new() { Id = 20, Name = "Actor Two" }
            });

        // Act
        await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(
            c => c.CreatePersonsAsync(It.Is<IEnumerable<PersonRegisterDto>>(dtos => dtos.Count() == 1), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    #endregion

    #region TMDB ID duplicate check

    [Fact]
    public async Task RegisterAsync_WhenMovieWithSameTmdbIdExists_SkipsRegistration()
    {
        // Arrange
        var aggregate = CreateMovieAggregate(tmdbExternalId: "550");
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MovieDetailDto { Id = 1, Title = "Test Movie" });

        // Act
        var result = await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert
        result.IsSkipped.Should().BeTrue();
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterAsync_WhenNoMovieWithSameTmdbIdExists_ProceedsWithRegistration()
    {
        // Arrange
        var aggregate = CreateMovieAggregate(tmdbExternalId: "550");
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync((MovieDetailDto?)null);

        // Act
        var result = await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert
        result.IsSkipped.Should().BeFalse();
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterAsync_WhenRuntimeIsProvided_IncludesRuntimeInCreateDto()
    {
        // Arrange
        var aggregate = CreateMovieAggregate(tmdbExternalId: "550", runtime: 142);
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);

        // Act
        await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(
            c => c.CreateMovieAsync(It.Is<MovieCreateDto>(dto => dto.Runtime == 142), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task RegisterAsync_WhenRegistrationSucceeds_ReturnsMovieId()
    {
        // Arrange
        var aggregate = CreateMovieAggregate(tmdbExternalId: "550");
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync((MovieDetailDto?)null);
        _mockApiClient.Setup(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MovieDetailDto { Id = 99, Title = "Test Movie" });

        // Act
        var result = await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert
        result.IsSkipped.Should().BeFalse();
        result.MovieId.Should().Be(99);
    }

    [Fact]
    public async Task RegisterAsync_WhenSkipped_ReturnsNullMovieId()
    {
        // Arrange
        var aggregate = CreateMovieAggregate(tmdbExternalId: "550");
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MovieDetailDto { Id = 1, Title = "Test Movie" });

        // Act
        var result = await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert
        result.IsSkipped.Should().BeTrue();
        result.MovieId.Should().BeNull();
    }

    #endregion

    #region Title + Release date duplicate check

    [Fact]
    public async Task RegisterAsync_WhenMovieWithSameTitleAndReleaseDateExists_SkipsRegistration()
    {
        // Arrange
        var releaseDate = new DateOnly(2000, 1, 1);
        var aggregate = CreateMovieAggregate(
            originalTitle: "Fight Club",
            localizedTitle: "ファイト・クラブ",
            releasedDate: releaseDate,
            tmdbExternalId: "550");
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);

        // No TMDB ID match
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync((MovieDetailDto?)null);

        // Original title search returns a movie with same title and release date
        _mockApiClient.Setup(c => c.SearchMoviesByTitleAsync("Fight Club", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MoviesList { Results = new List<MovieSummaryDto>
            {
                new() { Id = 99, Title = "ファイト・クラブ", OriginalTitle = "Fight Club", ReleasedDate = releaseDate }
            } });

        // Act
        var result = await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert
        result.IsSkipped.Should().BeTrue();
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterAsync_WhenLocalizedTitleMatchesReleaseDateExists_SkipsRegistration()
    {
        // Arrange
        var releaseDate = new DateOnly(2000, 1, 1);
        var aggregate = CreateMovieAggregate(
            originalTitle: "Fight Club",
            localizedTitle: "ファイト・クラブ",
            releasedDate: releaseDate,
            tmdbExternalId: "550");
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);

        // No TMDB ID match
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync((MovieDetailDto?)null);

        // Only localized title search (second query) returns a match
        _mockApiClient.Setup(c => c.SearchMoviesByTitleAsync("Fight Club", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MoviesList { Results = new List<MovieSummaryDto>() });
        _mockApiClient.Setup(c => c.SearchMoviesByTitleAsync("ファイト・クラブ", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MoviesList { Results = new List<MovieSummaryDto>
            {
                new() { Id = 99, Title = "ファイト・クラブ", OriginalTitle = "Fight Club", ReleasedDate = releaseDate }
            } });

        // Act
        var result = await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert
        result.IsSkipped.Should().BeTrue();
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterAsync_WhenMovieWithSameTitleButDifferentReleaseDateExists_ProceedsWithRegistration()
    {
        // Arrange
        var releaseDate = new DateOnly(2000, 1, 1);
        var differentReleaseDate = new DateOnly(2010, 5, 15);
        var aggregate = CreateMovieAggregate(
            originalTitle: "Fight Club",
            localizedTitle: "ファイト・クラブ",
            releasedDate: releaseDate,
            tmdbExternalId: "550");
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);

        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync((MovieDetailDto?)null);

        // Both title searches return a movie with same title but different release date
        _mockApiClient.Setup(c => c.SearchMoviesByTitleAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MoviesList { Results = new List<MovieSummaryDto>
            {
                new() { Id = 99, Title = "ファイト・クラブ", OriginalTitle = "Fight Club", ReleasedDate = differentReleaseDate }
            } });

        // Act
        var result = await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert
        result.IsSkipped.Should().BeFalse();
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterAsync_WhenMovieWithSameOriginalTitleAndReleaseDateExists_SkipsRegistration()
    {
        // Arrange
        var releaseDate = new DateOnly(2000, 1, 1);
        var aggregate = CreateMovieAggregate(
            originalTitle: "Fight Club",
            localizedTitle: "ファイト・クラブ",
            releasedDate: releaseDate,
            tmdbExternalId: "550");
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);

        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync((MovieDetailDto?)null);

        // Original title search returns a movie matched by OriginalTitle with same release date
        _mockApiClient.Setup(c => c.SearchMoviesByTitleAsync("Fight Club", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MoviesList { Results = new List<MovieSummaryDto>
            {
                new() { Id = 99, Title = "Different Title", OriginalTitle = "Fight Club", ReleasedDate = releaseDate }
            } });

        // Act
        var result = await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert
        result.IsSkipped.Should().BeTrue();
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterAsync_WhenNoDuplicateExists_ProceedsWithRegistration()
    {
        // Arrange
        var aggregate = CreateMovieAggregate();
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);

        // Act
        await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    #endregion

    #region RegisterFromDtoAsync

    private static MovieImportDto CreateMovieImportDto(
        string originalTitle = "Test Movie",
        string title = "テスト映画",
        DateOnly? releasedDate = null,
        IEnumerable<string>? genres = null,
        IEnumerable<string>? tags = null,
        IEnumerable<string>? productionCompanies = null,
        IEnumerable<string>? series = null,
        MovieImportCreditsDto? credits = null,
        IEnumerable<ExternalServiceIdRegisterDto>? externalIds = null,
        int? runtime = null)
    {
        return new MovieImportDto
        {
            OriginalTitle = originalTitle,
            Title = title,
            Overview = "Overview",
            ReleasedDate = releasedDate ?? new DateOnly(2000, 1, 1),
            Runtime = runtime,
            Genres = genres?.ToList() ?? new List<string>(),
            Tags = tags?.ToList() ?? new List<string>(),
            ProductionCompanies = productionCompanies?.ToList() ?? new List<string>(),
            Series = series?.ToList() ?? new List<string>(),
            Credits = credits ?? new MovieImportCreditsDto(),
            ExternalIds = externalIds?.ToList() ?? new List<ExternalServiceIdRegisterDto>()
        };
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenNoDuplicateExists_RegistersMovie()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        var dto = CreateMovieImportDto();

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenRegistrationSucceeds_ReturnsMovieId()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        _mockApiClient.Setup(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MovieDetailDto { Id = 42, Title = "Test Movie" });
        var dto = CreateMovieImportDto();

        // Act
        var result = await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert
        result.IsSkipped.Should().BeFalse();
        result.MovieId.Should().Be(42);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenSkipped_ReturnsNullMovieId()
    {
        // Arrange
        _mockApiClient.Setup(c => c.SearchMoviesByTitleAsync("Test Movie", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MoviesList { Results = new List<MovieSummaryDto>
            {
                new() { Id = 99, Title = "テスト映画", OriginalTitle = "Test Movie", ReleasedDate = new DateOnly(2000, 1, 1) }
            } });
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        var dto = CreateMovieImportDto(releasedDate: new DateOnly(2000, 1, 1));

        // Act
        var result = await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert
        result.IsSkipped.Should().BeTrue();
        result.MovieId.Should().BeNull();
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenMovieWithSameTmdbIdExists_SkipsRegistration()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MovieDetailDto { Id = 1, Title = "Test Movie" });
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());

        var dto = CreateMovieImportDto(externalIds: new[]
        {
            new ExternalServiceIdRegisterDto { Provider = ExternalProvider.Tmdb, ExternalId = "550" }
        });

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenMovieWithSameTitleAndReleaseDateExists_SkipsRegistration()
    {
        // Arrange
        var releaseDate = new DateOnly(2000, 1, 1);
        _mockApiClient.Setup(c => c.SearchMoviesByTitleAsync("Test Movie", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MoviesList { Results = new List<MovieSummaryDto>
            {
                new() { Id = 99, Title = "テスト映画", OriginalTitle = "Test Movie", ReleasedDate = releaseDate }
            } });
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());

        var dto = CreateMovieImportDto(releasedDate: releaseDate);

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenGenreExists_ReusesExistingGenre()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetGenresAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<GenreDto> { new() { Id = 10, Name = "Action" } });
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());

        var dto = CreateMovieImportDto(genres: new[] { "Action" });

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert: genre should not be created, existing one reused
        _mockApiClient.Verify(c => c.CreateGenreAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.GenreIds.Contains(10)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenGenreNotExists_CreatesNewGenre()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetGenresAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<GenreDto>());
        _mockApiClient.Setup(c => c.CreateGenresAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<GenreDto> { new() { Id = 20, Name = "Drama" } });
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());

        var dto = CreateMovieImportDto(genres: new[] { "Drama" });

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(c => c.CreateGenresAsync(
            It.Is<IEnumerable<string>>(names => names.Contains("Drama")),
            It.IsAny<CancellationToken>()), Times.Once);
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.GenreIds.Contains(20)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenTagExists_ReusesExistingTag()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto> { new() { Id = 5, Name = "dark" } });

        var dto = CreateMovieImportDto(tags: new[] { "dark" });

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert: tag should not be created, existing one reused
        _mockApiClient.Verify(c => c.CreateTagAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.TagIds.Contains(5L)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenTagNotExists_CreatesNewTag()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        _mockApiClient.Setup(c => c.CreateTagsAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto> { new() { Id = 7, Name = "thriller" } });

        var dto = CreateMovieImportDto(tags: new[] { "thriller" });

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(c => c.CreateTagsAsync(
            It.Is<IEnumerable<string>>(names => names.Contains("thriller")),
            It.IsAny<CancellationToken>()), Times.Once);
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.TagIds.Contains(7L)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenProductionCompanyExists_ReusesExistingCompany()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetProductionCompaniesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ProductionCompanyDto> { new() { Id = 3, Name = "Warner Bros." } });
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());

        var dto = CreateMovieImportDto(productionCompanies: new[] { "Warner Bros." });

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(c => c.CreateProductionCompanyAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.ProductionCompanyIds.Contains(3)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenProductionCompanyNotExists_CreatesNewCompany()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetProductionCompaniesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ProductionCompanyDto>());
        _mockApiClient.Setup(c => c.CreateProductionCompaniesAsync(It.IsAny<IEnumerable<string>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ProductionCompanyDto> { new() { Id = 8, Name = "New Studio" } });
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());

        var dto = CreateMovieImportDto(productionCompanies: new[] { "New Studio" });

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(c => c.CreateProductionCompaniesAsync(
            It.Is<IEnumerable<string>>(names => names.Contains("New Studio")),
            It.IsAny<CancellationToken>()), Times.Once);
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.ProductionCompanyIds.Contains(8)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenPersonExists_ReusesExistingPerson()
    {
        // Arrange
        _mockApiClient.Setup(c => c.SearchPersonAsync("Brad Pitt", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PersonSummaryDto { Id = 100, Name = "Brad Pitt" });
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());

        var credits = new MovieImportCreditsDto
        {
            Cast = new List<MovieImportCastCreditDto>
            {
                new() { Person = new PersonImportDto { Name = "Brad Pitt" }, CharacterName = "Tyler Durden" }
            }
        };
        var dto = CreateMovieImportDto(credits: credits);

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(c => c.CreatePersonsAsync(It.IsAny<IEnumerable<PersonRegisterDto>>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.Credits.Cast.Any(cast => cast.PersonId == 100)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenPersonNotExists_CreatesNewPerson()
    {
        // Arrange
        _mockApiClient.Setup(c => c.SearchPersonAsync("New Actor", It.IsAny<CancellationToken>()))
            .ReturnsAsync((PersonSummaryDto?)null);
        _mockApiClient.Setup(c => c.CreatePersonsAsync(It.IsAny<IEnumerable<PersonRegisterDto>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PersonDetailDto> { new() { Id = 200, Name = "New Actor" } });
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());

        var credits = new MovieImportCreditsDto
        {
            Crew = new List<MovieImportCrewCreditDto>
            {
                new() { Person = new PersonImportDto { Name = "New Actor" }, Job = CreditRole.Director }
            }
        };
        var dto = CreateMovieImportDto(credits: credits);

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(c => c.CreatePersonsAsync(
            It.Is<IEnumerable<PersonRegisterDto>>(dtos => dtos.Any(d => d.Name == "New Actor")),
            It.IsAny<CancellationToken>()), Times.Once);
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.Credits.Crew.Any(crew => crew.PersonId == 200)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenSeriesExists_ReusesExistingSeries()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetSeriesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SeriesDto> { new() { Id = 42, Name = "The Matrix Collection" } });
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());

        var dto = CreateMovieImportDto(series: new[] { "The Matrix Collection" });

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert: series should not be created, existing one reused
        _mockApiClient.Verify(c => c.CreateSeriesAsync(It.IsAny<SeriesDto>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.SeriesIds.Contains(42)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_WhenSeriesNotExists_CreatesNewSeries()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetSeriesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<SeriesDto>());
        _mockApiClient.Setup(c => c.CreateSeriesAsync(
                It.Is<SeriesDto>(s => s.Name == "New Trilogy"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SeriesDto { Id = 55, Name = "New Trilogy" });
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());

        var dto = CreateMovieImportDto(series: new[] { "New Trilogy" });

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(c => c.CreateSeriesAsync(
            It.Is<SeriesDto>(s => s.Name == "New Trilogy"),
            It.IsAny<CancellationToken>()), Times.Once);
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.SeriesIds.Contains(55)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    #endregion

    #region 画像登録

    [Fact]
    public async Task RegisterAsync_画像URLをそのままMovieCollectorAPIに渡して登録する()
    {
        // Arrange
        const string originalImageUrl = "https://image.tmdb.org/t/p/original/poster.jpg";

        var movie = new MovieMetadata(
            OriginalTitle: "Test Movie",
            LocalizedTitle: "テスト映画",
            Overview: "Overview",
            ReleasedDate: new DateOnly(2000, 1, 1),
            Countries: Array.Empty<CountryMetadata>(),
            Languages: Array.Empty<LanguageMetadata>(),
            Genres: Array.Empty<GenreMetadata>(),
            Credits: Array.Empty<MovieCreditMetadata>(),
            SeriesName: null,
            SeriesPosterPath: null,
            Images: new[] { new ImageMetadata(originalImageUrl, null) },
            ExternalIds: new[] { new ExternalIdMetadata(ExternalProvider.Tmdb, "550", null) },
            ProductionCompanies: Array.Empty<ProductionCompanyMetadata>());
        var aggregate = new MovieAggregate(movie, Array.Empty<PersonMetadata>());

        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);

        // Act
        await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert: 画像 URL は変換されず映画登録 API にそのまま渡される
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.Images.Any(i => i.Path == originalImageUrl)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_画像URLをそのままMovieCollectorAPIに渡して登録する()
    {
        // Arrange
        const string originalImageUrl = "https://image.tmdb.org/t/p/original/poster.jpg";

        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());

        var dto = CreateMovieImportDto();
        dto.Images = new List<RegisterImageDto> { new RegisterImageDto { Path = originalImageUrl } };

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert: 画像 URL は変換されず映画登録 API にそのまま渡される
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.Images.Any(i => i.Path == originalImageUrl)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterAsync_アップロードモードでは画像をダウンロードしてアップロードする()
    {
        // Arrange
        const string imageUrl = "https://image.tmdb.org/t/p/original/poster.jpg";
        var orchestrator = CreateOrchestrator(ImageRegistrationMode.Upload);

        var movie = new MovieMetadata(
            OriginalTitle: "Test Movie",
            LocalizedTitle: "テスト映画",
            Overview: "Overview",
            ReleasedDate: new DateOnly(2000, 1, 1),
            Countries: Array.Empty<CountryMetadata>(),
            Languages: Array.Empty<LanguageMetadata>(),
            Genres: Array.Empty<GenreMetadata>(),
            Credits: Array.Empty<MovieCreditMetadata>(),
            SeriesName: null,
            SeriesPosterPath: null,
            Images: new[] { new ImageMetadata(imageUrl, null) },
            ExternalIds: new[] { new ExternalIdMetadata(ExternalProvider.Tmdb, "550", null) },
            ProductionCompanies: Array.Empty<ProductionCompanyMetadata>());
        var aggregate = new MovieAggregate(movie, Array.Empty<PersonMetadata>());

        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);
        _mockImageDownloader.Setup(d => d.DownloadAsync(imageUrl, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DownloadedImage(new byte[] { 1, 2, 3 }, "poster.jpg", "image/jpeg"));

        // Act
        await orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert: 映画登録 API には画像を含めず、登録後にファイルとしてアップロードする
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.Images.Count == 0),
            It.IsAny<CancellationToken>()), Times.Once);
        _mockApiClient.Verify(c => c.UploadMovieImageAsync(
            1L, It.Is<byte[]>(b => b.Length == 3), "poster.jpg", "image/jpeg", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterAsync_アップロードモードでは人物画像もアップロードする()
    {
        // Arrange
        const string personImageUrl = "https://image.tmdb.org/t/p/original/actor.jpg";
        var orchestrator = CreateOrchestrator(ImageRegistrationMode.Upload);

        var personKey = new PersonKey(ExternalProvider.Tmdb, "actor1");
        var persons = new[]
        {
            new PersonMetadata(personKey, "Actor One", null, null, null, null, null,
                new[] { new ImageMetadata(personImageUrl, null) }, Array.Empty<ExternalIdMetadata>()),
        };
        var aggregate = CreateMovieAggregate(persons: persons);

        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);
        _mockApiClient.Setup(c => c.SearchPersonAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PersonSummaryDto?)null);
        _mockApiClient.Setup(c => c.CreatePersonsAsync(It.IsAny<IEnumerable<PersonRegisterDto>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PersonDetailDto> { new() { Id = 10, Name = "Actor One" } });
        _mockImageDownloader.Setup(d => d.DownloadAsync(personImageUrl, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DownloadedImage(new byte[] { 1 }, "actor.jpg", "image/jpeg"));

        // Act
        await orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert: 人物登録 API には画像 URL を含めず、登録後にファイルとしてアップロードする
        _mockApiClient.Verify(c => c.CreatePersonsAsync(
            It.Is<IEnumerable<PersonRegisterDto>>(dtos => dtos.All(d => d.ImageUrls.Count == 0)),
            It.IsAny<CancellationToken>()), Times.Once);
        _mockApiClient.Verify(c => c.UploadPersonImageAsync(
            10L, It.IsAny<byte[]>(), "actor.jpg", "image/jpeg", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterAsync_アップロードモードで画像取得に失敗しても登録は成功する()
    {
        // Arrange
        const string imageUrl = "https://image.tmdb.org/t/p/original/poster.jpg";
        var orchestrator = CreateOrchestrator(ImageRegistrationMode.Upload);

        var movie = new MovieMetadata(
            OriginalTitle: "Test Movie",
            LocalizedTitle: "テスト映画",
            Overview: "Overview",
            ReleasedDate: new DateOnly(2000, 1, 1),
            Countries: Array.Empty<CountryMetadata>(),
            Languages: Array.Empty<LanguageMetadata>(),
            Genres: Array.Empty<GenreMetadata>(),
            Credits: Array.Empty<MovieCreditMetadata>(),
            SeriesName: null,
            SeriesPosterPath: null,
            Images: new[] { new ImageMetadata(imageUrl, null) },
            ExternalIds: new[] { new ExternalIdMetadata(ExternalProvider.Tmdb, "550", null) },
            ProductionCompanies: Array.Empty<ProductionCompanyMetadata>());
        var aggregate = new MovieAggregate(movie, Array.Empty<PersonMetadata>());

        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);
        _mockImageDownloader.Setup(d => d.DownloadAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("ダウンロード失敗"));

        // Act
        var result = await orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None);

        // Assert: 画像アップロードに失敗しても映画登録自体は成功する
        result.IsSkipped.Should().BeFalse();
        result.MovieId.Should().Be(1);
        _mockApiClient.Verify(c => c.UploadMovieImageAsync(
            It.IsAny<long>(), It.IsAny<byte[]>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_アップロードモードでは画像をダウンロードしてアップロードする()
    {
        // Arrange
        const string imageUrl = "https://image.tmdb.org/t/p/original/poster.jpg";
        var orchestrator = CreateOrchestrator(ImageRegistrationMode.Upload);

        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        _mockImageDownloader.Setup(d => d.DownloadAsync(imageUrl, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DownloadedImage(new byte[] { 1, 2, 3 }, "poster.jpg", "image/jpeg"));

        var dto = CreateMovieImportDto();
        dto.Images = new List<RegisterImageDto> { new RegisterImageDto { Path = imageUrl } };

        // Act
        await orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None);

        // Assert: 映画登録 API には画像を含めず、登録後にファイルとしてアップロードする
        _mockApiClient.Verify(c => c.CreateMovieAsync(
            It.Is<MovieCreateDto>(m => m.Images.Count == 0),
            It.IsAny<CancellationToken>()), Times.Once);
        _mockApiClient.Verify(c => c.UploadMovieImageAsync(
            1L, It.IsAny<byte[]>(), "poster.jpg", "image/jpeg", It.IsAny<CancellationToken>()), Times.Once);
    }

    #endregion

    #region UpdateFromDtoAsync

    [Fact]
    public async Task UpdateFromDtoAsync_WhenMovieExistsByExternalId_CallsUpdateMovieAsync()
    {
        // Arrange
        var existingMovie = new MovieDetailDto
        {
            Id = 42,
            Title = "テスト映画",
            OriginalTitle = "Test Movie",
            Images = new List<ImageDto>()
        };
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingMovie);
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        _mockApiClient.Setup(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingMovie);

        var dto = CreateMovieImportDto(externalIds: new[]
        {
            new ExternalServiceIdRegisterDto { Provider = ExternalProvider.Tmdb, ExternalId = "550" }
        });

        // Act
        await _orchestrator.UpdateFromDtoAsync(dto, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(c => c.UpdateMovieAsync(42L, It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateFromDtoAsync_WhenMovieNotFound_SkipsUpdate()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());

        var dto = CreateMovieImportDto(externalIds: new[]
        {
            new ExternalServiceIdRegisterDto { Provider = ExternalProvider.Tmdb, ExternalId = "9999" }
        });

        // Act
        await _orchestrator.UpdateFromDtoAsync(dto, CancellationToken.None);

        // Assert: update should not be called since movie doesn't exist
        _mockApiClient.Verify(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateFromDtoAsync_WhenMovieFoundByTitle_CallsUpdateMovieAsync()
    {
        // Arrange
        var releaseDate = new DateOnly(2000, 1, 1);
        var existingMovie = new MovieDetailDto
        {
            Id = 99,
            Title = "テスト映画",
            OriginalTitle = "Test Movie",
            Images = new List<ImageDto>()
        };
        _mockApiClient.Setup(c => c.SearchMoviesByTitleAsync("Test Movie", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MoviesList { Results = new List<MovieSummaryDto>
            {
                new() { Id = 99, Title = "テスト映画", OriginalTitle = "Test Movie", ReleasedDate = releaseDate }
            } });
        _mockApiClient.Setup(c => c.GetMovieByIdAsync(99L, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingMovie);
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        _mockApiClient.Setup(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingMovie);

        var dto = CreateMovieImportDto(releasedDate: releaseDate);

        // Act
        await _orchestrator.UpdateFromDtoAsync(dto, CancellationToken.None);

        // Assert
        _mockApiClient.Verify(c => c.UpdateMovieAsync(99L, It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateFromDtoAsync_WhenMovieHasImages_PreservesExistingImages()
    {
        // Arrange
        var existingImages = new List<ImageDto>
        {
            new() { Id = 1, Path = "https://example.com/existing-poster.jpg", Description = "Poster" }
        };
        var existingMovie = new MovieDetailDto
        {
            Id = 42,
            Title = "テスト映画",
            OriginalTitle = "Test Movie",
            Images = existingImages
        };
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingMovie);
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        _mockApiClient.Setup(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingMovie);

        var dto = CreateMovieImportDto(externalIds: new[]
        {
            new ExternalServiceIdRegisterDto { Provider = ExternalProvider.Tmdb, ExternalId = "550" }
        });
        // JSON に異なる画像を設定しても、既存の画像が保持されること
        dto.Images = new List<RegisterImageDto>
        {
            new() { Path = "https://example.com/new-image.jpg", Description = "New Image" }
        };

        // Act
        await _orchestrator.UpdateFromDtoAsync(dto, CancellationToken.None);

        // Assert: 既存の画像が更新リクエストに含まれ、JSON の新しい画像は含まれないこと
        _mockApiClient.Verify(c => c.UpdateMovieAsync(
            42L,
            It.Is<MovieUpdateRequestDto>(m =>
                m.Images.Count == 1 &&
                m.Images[0].Path == "https://example.com/existing-poster.jpg"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateFromDtoAsync_WhenReleasedDateIsNull_UsesExistingReleasedDate()
    {
        // Arrange: JSON に releasedDate がない場合、既存の値を保持すること
        var existingReleaseDate = new DateOnly(1999, 10, 15);
        var existingMovie = new MovieDetailDto
        {
            Id = 42,
            Title = "テスト映画",
            OriginalTitle = "Test Movie",
            ReleasedDate = existingReleaseDate,
            Images = new List<ImageDto>()
        };
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingMovie);
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        _mockApiClient.Setup(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingMovie);

        var dto = CreateMovieImportDto(externalIds: new[]
        {
            new ExternalServiceIdRegisterDto { Provider = ExternalProvider.Tmdb, ExternalId = "550" }
        });
        dto.ReleasedDate = null; // 公開日を未指定

        // Act
        await _orchestrator.UpdateFromDtoAsync(dto, CancellationToken.None);

        // Assert: 既存の ReleasedDate が更新リクエストに含まれること
        _mockApiClient.Verify(c => c.UpdateMovieAsync(
            42L,
            It.Is<MovieUpdateRequestDto>(m => m.ReleasedDate == existingReleaseDate),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateFromDtoAsync_WhenRuntimeIsNull_UsesExistingRuntime()
    {
        // Arrange: JSON に runtime がない場合、既存の値を保持すること
        var existingMovie = new MovieDetailDto
        {
            Id = 42,
            Title = "テスト映画",
            OriginalTitle = "Test Movie",
            Runtime = 120,
            Images = new List<ImageDto>()
        };
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingMovie);
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        _mockApiClient.Setup(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingMovie);

        var dto = CreateMovieImportDto(externalIds: new[]
        {
            new ExternalServiceIdRegisterDto { Provider = ExternalProvider.Tmdb, ExternalId = "550" }
        });
        dto.Runtime = null; // 上映時間を未指定

        // Act
        await _orchestrator.UpdateFromDtoAsync(dto, CancellationToken.None);

        // Assert: 既存の Runtime が更新リクエストに含まれること
        _mockApiClient.Verify(c => c.UpdateMovieAsync(
            42L,
            It.Is<MovieUpdateRequestDto>(m => m.Runtime == 120),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateFromDtoAsync_WhenRuntimeIsProvided_OverwritesExistingRuntime()
    {
        // Arrange: JSON に runtime がある場合、その値で上書きすること
        var existingMovie = new MovieDetailDto
        {
            Id = 42,
            Title = "テスト映画",
            OriginalTitle = "Test Movie",
            Runtime = 120,
            Images = new List<ImageDto>()
        };
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingMovie);
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        _mockApiClient.Setup(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingMovie);

        var dto = CreateMovieImportDto(
            externalIds: new[]
            {
                new ExternalServiceIdRegisterDto { Provider = ExternalProvider.Tmdb, ExternalId = "550" }
            },
            runtime: 150);

        // Act
        await _orchestrator.UpdateFromDtoAsync(dto, CancellationToken.None);

        // Assert: 新しい Runtime が更新リクエストに含まれること
        _mockApiClient.Verify(c => c.UpdateMovieAsync(
            42L,
            It.Is<MovieUpdateRequestDto>(m => m.Runtime == 150),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    #endregion

    #region 重複時の更新モード

    [Fact]
    public async Task RegisterAsync_更新モードで既存映画が存在する場合_スキップせず更新する()
    {
        // Arrange
        var aggregate = CreateMovieAggregate(tmdbExternalId: "550");
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);
        var existing = new MovieDetailDto { Id = 7, Title = "既存映画" };
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _mockApiClient.Setup(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);

        // Act
        var result = await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None, DuplicateHandlingMode.Update);

        // Assert
        result.IsSkipped.Should().BeFalse();
        result.MovieId.Should().Be(7);
        _mockApiClient.Verify(c => c.UpdateMovieAsync(7L, It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterAsync_更新モードで既存映画が存在しない場合_新規登録する()
    {
        // Arrange
        var aggregate = CreateMovieAggregate(tmdbExternalId: "550");
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);

        // Act
        var result = await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None, DuplicateHandlingMode.Update);

        // Assert
        result.IsSkipped.Should().BeFalse();
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockApiClient.Verify(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterAsync_更新モードで新しい値が空の場合_既存のジャンルを保持する()
    {
        // Arrange: aggregate のジャンルは空。既存映画はジャンルを保持している
        var aggregate = CreateMovieAggregate(tmdbExternalId: "550");
        _mockProvider.Setup(p => p.GetMovieAsync("550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(aggregate);
        var existing = new MovieDetailDto
        {
            Id = 7,
            OriginalTitle = "既存原題",
            Title = "既存邦題",
            Genres = new List<GenreDto> { new() { Id = 33, Name = "ドラマ" } }
        };
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _mockApiClient.Setup(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);

        // Act
        await _orchestrator.RegisterAsync(TmdbMovieId, CancellationToken.None, DuplicateHandlingMode.Update);

        // Assert: 新しいジャンルが空のため既存ジャンル(33)が保持される
        _mockApiClient.Verify(c => c.UpdateMovieAsync(
            7L,
            It.Is<MovieUpdateRequestDto>(m => m.GenreIds.Count == 1 && m.GenreIds[0] == 33),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_更新モードで既存映画が存在する場合_スキップせず更新する()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        var existing = new MovieDetailDto { Id = 42, OriginalTitle = "既存原題", Title = "既存邦題", Overview = "既存概要" };
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _mockApiClient.Setup(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        var dto = CreateMovieImportDto(externalIds: new[]
        {
            new ExternalServiceIdRegisterDto { Provider = ExternalProvider.Tmdb, ExternalId = "550" }
        });

        // Act
        var result = await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None, DuplicateHandlingMode.Update);

        // Assert
        result.IsSkipped.Should().BeFalse();
        result.MovieId.Should().Be(42);
        _mockApiClient.Verify(c => c.UpdateMovieAsync(42L, It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_更新モードで新しい概要が空の場合_既存概要を保持する()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        var existing = new MovieDetailDto { Id = 42, OriginalTitle = "既存原題", Title = "既存邦題", Overview = "既存概要" };
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _mockApiClient.Setup(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        var dto = CreateMovieImportDto(externalIds: new[]
        {
            new ExternalServiceIdRegisterDto { Provider = ExternalProvider.Tmdb, ExternalId = "550" }
        });
        dto.Overview = string.Empty; // 空の概要は更新しない
        dto.Title = "新しい邦題";     // 空でないタイトルは更新される

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None, DuplicateHandlingMode.Update);

        // Assert: 概要は既存値を保持し、タイトルは新しい値で更新される
        _mockApiClient.Verify(c => c.UpdateMovieAsync(
            42L,
            It.Is<MovieUpdateRequestDto>(m => m.Overview == "既存概要" && m.Title == "新しい邦題"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_スキップモードで既存映画が存在する場合_更新しない()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MovieDetailDto { Id = 42, Title = "既存映画" });
        var dto = CreateMovieImportDto(externalIds: new[]
        {
            new ExternalServiceIdRegisterDto { Provider = ExternalProvider.Tmdb, ExternalId = "550" }
        });

        // Act
        var result = await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None, DuplicateHandlingMode.Skip);

        // Assert
        result.IsSkipped.Should().BeTrue();
        _mockApiClient.Verify(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockApiClient.Verify(c => c.CreateMovieAsync(It.IsAny<MovieCreateDto>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task RegisterFromDtoAsync_更新モードでは新しいクレジット画像外部IDを送り置換する()
    {
        // Arrange
        _mockApiClient.Setup(c => c.GetTagsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<TagDto>());
        var existing = new MovieDetailDto { Id = 42, OriginalTitle = "既存原題", Title = "既存邦題" };
        _mockApiClient.Setup(c => c.GetMovieByExternalIdAsync("tmdb", "550", It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _mockApiClient.Setup(c => c.UpdateMovieAsync(It.IsAny<long>(), It.IsAny<MovieUpdateRequestDto>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        // 人物は新規作成される
        _mockApiClient.Setup(c => c.SearchPersonAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((PersonSummaryDto?)null);
        _mockApiClient.Setup(c => c.CreatePersonsAsync(It.IsAny<IEnumerable<PersonRegisterDto>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<PersonDetailDto> { new() { Id = 7, Name = "俳優A" } });

        // クレジット・画像・外部ID 付きの dto
        var credits = new MovieImportCreditsDto();
        credits.Cast.Add(new MovieImportCastCreditDto { Person = new PersonImportDto { Name = "俳優A" }, CharacterName = "役名" });
        var dto = CreateMovieImportDto(
            credits: credits,
            externalIds: new[] { new ExternalServiceIdRegisterDto { Provider = ExternalProvider.Tmdb, ExternalId = "550" } });
        dto.Images = new List<RegisterImageDto>
        {
            new() { Path = "http://img/1.jpg" },
            new() { Path = "http://img/2.jpg" },
        };

        // Act
        await _orchestrator.RegisterFromDtoAsync(dto, CancellationToken.None, DuplicateHandlingMode.Update);

        // Assert: 新しいクレジット・画像・外部IDが更新リクエストに含まれる（置換）
        _mockApiClient.Verify(c => c.UpdateMovieAsync(
            42L,
            It.Is<MovieUpdateRequestDto>(m =>
                m.Credits.Cast.Count == 1 &&
                m.Images.Count == 2 &&
                m.ExternalIds.Count == 1),
            It.IsAny<CancellationToken>()), Times.Once);
        // クレジット更新のため人物登録が行われる
        _mockApiClient.Verify(c => c.SearchPersonAsync("俳優A", It.IsAny<CancellationToken>()), Times.Once);
    }

    #endregion
}
