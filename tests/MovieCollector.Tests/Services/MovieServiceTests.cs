using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using MovieRegistry.Catalog.API.Application.Common;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.Enums;

namespace MovieCollector.Tests.Services;

public class MovieServiceTests
{
    private readonly Mock<ILogger<MovieService>> _mockLogger;
    private readonly Mock<IMovieRepository> _mockRepo;
    private readonly Mock<IMovieCacheService> _mockCache;
    private readonly Mock<IUserMovieOwnershipRepository> _mockOwnershipRepo;
    private readonly Mock<IUserMovieReviewRepository> _mockReviewRepo;
    private readonly MovieDbContext _tagDb;
    private readonly TagRepository _tagRepository;
    private readonly Mock<IMovieWatchProviderQueue> _mockWatchProviderQueue;
    private readonly MovieWatchProviderOptions _watchProviderOptions;
    private readonly MovieService _service;

    public MovieServiceTests()
    {
        _mockLogger = new Mock<ILogger<MovieService>>();
        _mockRepo = new Mock<IMovieRepository>();
        _mockCache = new Mock<IMovieCacheService>();
        _mockOwnershipRepo = new Mock<IUserMovieOwnershipRepository>();
        _mockReviewRepo = new Mock<IUserMovieReviewRepository>();

        // ユーザーコンテキスト情報は既定で空を返すようにモックを設定する
        _mockOwnershipRepo.Setup(r => r.GetOwnedMovieIdsAsync(It.IsAny<Guid>(), It.IsAny<IEnumerable<long>>()))
            .ReturnsAsync(new HashSet<long>());
        _mockReviewRepo.Setup(r => r.GetByMovieIdsAsync(It.IsAny<Guid>(), It.IsAny<IEnumerable<long>>()))
            .ReturnsAsync(new Dictionary<long, int>());

        // キャッシュミスを返すようにモックを設定する
        _mockCache.Setup(c => c.GetByIdAsync(It.IsAny<long>()))
            .ReturnsAsync((MovieDetailDto?)null);
        _mockCache.Setup(c => c.GetByExternalIdAsync(It.IsAny<ExternalProvider>(), It.IsAny<string>()))
            .ReturnsAsync((MovieDetailDto?)null);
        _mockCache.Setup(c => c.SetByIdAsync(It.IsAny<long>(), It.IsAny<MovieDetailDto>()))
            .Returns(Task.CompletedTask);
        _mockCache.Setup(c => c.SetByExternalIdAsync(It.IsAny<ExternalProvider>(), It.IsAny<string>(), It.IsAny<MovieDetailDto>()))
            .Returns(Task.CompletedTask);
        _mockCache.Setup(c => c.InvalidateAsync(It.IsAny<long>(), It.IsAny<IEnumerable<ExternalServiceId>>()))
            .Returns(Task.CompletedTask);

        var options = new DbContextOptionsBuilder<MovieDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        _tagDb = new MovieDbContext(options);
        _tagRepository = new TagRepository(NullLogger<TagRepository>.Instance, _tagDb);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Tmdb:ImageBaseUrl"] = "https://image.tmdb.org/t/p/original",
            })
            .Build();

        _mockWatchProviderQueue = new Mock<IMovieWatchProviderQueue>();
        _mockWatchProviderQueue.Setup(q => q.TryEnqueue(It.IsAny<long>())).Returns(true);
        _watchProviderOptions = new MovieWatchProviderOptions();

        _service = new MovieService(
            _tagDb,
            _mockLogger.Object,
            _mockRepo.Object,
            new MovieMapper(),
            _mockCache.Object,
            _mockOwnershipRepo.Object,
            _mockReviewRepo.Object,
            _tagRepository,
            new MovieWatchProviderResolver(configuration),
            _mockWatchProviderQueue.Object,
            Options.Create(_watchProviderOptions));
    }

    #region UpdateMovieAsync - 関連エンティティの扱い

    [Fact]
    public async Task UpdateMovieAsync_クレジットはスカラー更新グラフから除外される()
    {
        // Arrange: AsNoTracking で読み込んだ既存の関連を含むグラフをそのまま更新すると主キー違反になるため、
        // クレジット等の関連はスカラー更新グラフから外し、リポジトリの置換メソッドで個別に反映する。
        var dto = new MovieUpdateDto
        {
            Id = 10,
            OriginalTitle = "Test",
            Title = "Test",
            Credits = new MovieCreditsInputDto
            {
                Crew = new List<MovieCrewCreditInputDto>
                {
                    new() { PersonId = 5, Job = CreditRole.Director },
                }
            }
        };

        var existingMovie = new Movie { Id = 10, Title = "Test", OriginalTitle = "Test", Credits = new List<MovieCredit>() };
        Movie? capturedMovie = null;
        var updatedMovie = new Movie { Id = 10, Title = "Test", OriginalTitle = "Test", Credits = new List<MovieCredit>() };
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo
            .Setup(r => r.UpdateMovieAsync(It.IsAny<Movie>()))
            .Callback<Movie>(m => capturedMovie = m)
            .ReturnsAsync(updatedMovie);

        // Act
        await _service.UpdateMovieAsync(dto);

        // Assert: クレジットはスカラー更新の対象から外れている
        capturedMovie!.Credits.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateMovieAsync_新しいクレジット画像外部IDが指定された場合_置換する()
    {
        // Arrange: 非空のクレジット・画像・外部IDが指定された場合、置換メソッドが呼ばれること
        var dto = new MovieUpdateDto
        {
            Id = 10,
            OriginalTitle = "Test",
            Title = "Test",
            Credits = new MovieCreditsInputDto
            {
                Crew = new List<MovieCrewCreditInputDto> { new() { PersonId = 5, Job = CreditRole.Director } }
            },
            Images = new List<RegisterImageDTO> { new() { Path = "http://img/1.jpg" }, new() { Path = "http://img/2.jpg" } },
            ExternalIds = new List<ExternalServiceIdUpdateDTO> { new() { Provider = ExternalProvider.Tmdb, ExternalId = "550" } }
        };

        var existingMovie = new Movie { Id = 10, Title = "Test", OriginalTitle = "Test", Credits = new List<MovieCredit>() };
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo.Setup(r => r.UpdateMovieAsync(It.IsAny<Movie>())).ReturnsAsync(existingMovie);

        // Act
        await _service.UpdateMovieAsync(dto);

        // Assert
        _mockRepo.Verify(r => r.SetMovieCreditsAsync(10, It.Is<IEnumerable<MovieCredit>>(c => c.Count() == 1)), Times.Once);
        _mockRepo.Verify(r => r.SetMovieImagesAsync(10, It.Is<IEnumerable<Image>>(i => i.Count() == 2)), Times.Once);
        _mockRepo.Verify(r => r.SetMovieExternalIdsAsync(10, It.Is<IEnumerable<ExternalServiceId>>(e => e.Count() == 1)), Times.Once);
    }

    [Fact]
    public async Task UpdateMovieAsync_クレジット画像外部IDが空の場合_置換せず既存を保持する()
    {
        // Arrange: 空のクレジット・画像・外部IDの場合、置換メソッドは呼ばれない（既存を保持）
        var dto = new MovieUpdateDto { Id = 10, OriginalTitle = "Test", Title = "Test" };

        var existingMovie = new Movie { Id = 10, Title = "Test", OriginalTitle = "Test", Credits = new List<MovieCredit>() };
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo.Setup(r => r.UpdateMovieAsync(It.IsAny<Movie>())).ReturnsAsync(existingMovie);

        // Act
        await _service.UpdateMovieAsync(dto);

        // Assert
        _mockRepo.Verify(r => r.SetMovieCreditsAsync(It.IsAny<long>(), It.IsAny<IEnumerable<MovieCredit>>()), Times.Never);
        _mockRepo.Verify(r => r.SetMovieImagesAsync(It.IsAny<long>(), It.IsAny<IEnumerable<Image>>()), Times.Never);
        _mockRepo.Verify(r => r.SetMovieExternalIdsAsync(It.IsAny<long>(), It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Never);
    }

    [Fact]
    public async Task UpdateMovieAsync_WhenReleasedDateIsNull_PreservesExistingReleasedDate()
    {
        // Arrange: ReleasedDate が null の場合は既存の値が保持されること
        var originalReleaseDate = new DateOnly(1999, 10, 15);
        var dto = new MovieUpdateDto
        {
            Id = 10,
            OriginalTitle = "Test",
            Title = "Test",
            ReleasedDate = null // 未指定
        };

        var existingMovie = new Movie
        {
            Id = 10,
            Title = "Test",
            OriginalTitle = "Test",
            ReleasedDate = originalReleaseDate,
            Credits = new List<MovieCredit>()
        };
        Movie? capturedMovie = null;
        var updatedMovie = new Movie { Id = 10, Title = "Test", OriginalTitle = "Test", ReleasedDate = originalReleaseDate, Credits = new List<MovieCredit>() };
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo
            .Setup(r => r.UpdateMovieAsync(It.IsAny<Movie>()))
            .Callback<Movie>(m => capturedMovie = m)
            .ReturnsAsync(updatedMovie);

        // Act
        await _service.UpdateMovieAsync(dto);

        // Assert: 既存の ReleasedDate が保持されていること
        capturedMovie!.ReleasedDate.Should().Be(originalReleaseDate);
    }

    [Fact]
    public async Task UpdateMovieAsync_WhenReleasedDateIsProvided_UpdatesReleasedDate()
    {
        // Arrange: ReleasedDate が指定された場合は新しい値に更新されること
        var originalReleaseDate = new DateOnly(1999, 10, 15);
        var newReleaseDate = new DateOnly(2000, 1, 1);
        var dto = new MovieUpdateDto
        {
            Id = 10,
            OriginalTitle = "Test",
            Title = "Test",
            ReleasedDate = newReleaseDate
        };

        var existingMovie = new Movie
        {
            Id = 10,
            Title = "Test",
            OriginalTitle = "Test",
            ReleasedDate = originalReleaseDate,
            Credits = new List<MovieCredit>()
        };
        Movie? capturedMovie = null;
        var updatedMovie = new Movie { Id = 10, Title = "Test", OriginalTitle = "Test", ReleasedDate = newReleaseDate, Credits = new List<MovieCredit>() };
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo
            .Setup(r => r.UpdateMovieAsync(It.IsAny<Movie>()))
            .Callback<Movie>(m => capturedMovie = m)
            .ReturnsAsync(updatedMovie);

        // Act
        await _service.UpdateMovieAsync(dto);

        // Assert: 新しい ReleasedDate に更新されていること
        capturedMovie!.ReleasedDate.Should().Be(newReleaseDate);
    }

    #endregion

    #region AddMovieAsync - duplicate credit deduplication

    [Fact]
    public async Task AddMovieAsync_WhenCastHasDuplicatePersonIdRole_DeduplicatesBeforeSaving()
    {
        // Arrange: same PersonId appears twice as Cast
        var dto = new MovieCreateDto
        {
            OriginalTitle = "Test",
            Title = "Test",
            Credits = new MovieCreditsInputDto
            {
                Cast = new List<MovieCastCreditInputDto>
                {
                    new() { PersonId = 1, CharacterName = "Character A" },
                    new() { PersonId = 1, CharacterName = "Character B" }, // duplicate PersonId + Cast role
                }
            }
        };

        Movie? capturedMovie = null;
        var savedMovie = new Movie { Id = 99, Title = "Test", OriginalTitle = "Test", Credits = new List<MovieCredit>() };
        _mockRepo
            .Setup(r => r.AddMovieAsync(It.IsAny<Movie>()))
            .Callback<Movie>(m => capturedMovie = m)
            .ReturnsAsync(savedMovie);
        _mockRepo
            .Setup(r => r.GetMovieByIdAsync(99))
            .ReturnsAsync(savedMovie);

        // Act
        await _service.AddMovieAsync(dto);

        // Assert: only one Cast credit for PersonId=1 was passed to the repository
        capturedMovie!.Credits.Should().HaveCount(1);
        capturedMovie.Credits.Single(c => c.PersonId == 1 && c.Role == CreditRole.Cast)
            .CharacterName.Should().Be("Character A");
    }

    [Fact]
    public async Task AddMovieAsync_WhenCrewHasDuplicatePersonIdRole_DeduplicatesBeforeSaving()
    {
        // Arrange: same PersonId appears twice with same crew role
        var dto = new MovieCreateDto
        {
            OriginalTitle = "Test",
            Title = "Test",
            Credits = new MovieCreditsInputDto
            {
                Crew = new List<MovieCrewCreditInputDto>
                {
                    new() { PersonId = 2, Job = CreditRole.Director },
                    new() { PersonId = 2, Job = CreditRole.Director }, // duplicate PersonId + Director role
                }
            }
        };

        Movie? capturedMovie = null;
        var savedMovie = new Movie { Id = 99, Title = "Test", OriginalTitle = "Test", Credits = new List<MovieCredit>() };
        _mockRepo
            .Setup(r => r.AddMovieAsync(It.IsAny<Movie>()))
            .Callback<Movie>(m => capturedMovie = m)
            .ReturnsAsync(savedMovie);
        _mockRepo
            .Setup(r => r.GetMovieByIdAsync(99))
            .ReturnsAsync(savedMovie);

        // Act
        await _service.AddMovieAsync(dto);

        // Assert: only one Director credit for PersonId=2 was passed to the repository
        capturedMovie!.Credits.Should().HaveCount(1);
        capturedMovie.Credits.Should().ContainSingle(c => c.PersonId == 2 && c.Role == CreditRole.Director);
    }

    [Fact]
    public async Task AddMovieAsync_WhenSamePersonHasDifferentRoles_KeepsBothCredits()
    {
        // Arrange: same PersonId has both Cast and Director roles (different keys → both kept)
        var dto = new MovieCreateDto
        {
            OriginalTitle = "Test",
            Title = "Test",
            Credits = new MovieCreditsInputDto
            {
                Cast = new List<MovieCastCreditInputDto>
                {
                    new() { PersonId = 3, CharacterName = "Character C" }
                },
                Crew = new List<MovieCrewCreditInputDto>
                {
                    new() { PersonId = 3, Job = CreditRole.Director }
                }
            }
        };

        Movie? capturedMovie = null;
        var savedMovie = new Movie { Id = 99, Title = "Test", OriginalTitle = "Test", Credits = new List<MovieCredit>() };
        _mockRepo
            .Setup(r => r.AddMovieAsync(It.IsAny<Movie>()))
            .Callback<Movie>(m => capturedMovie = m)
            .ReturnsAsync(savedMovie);
        _mockRepo
            .Setup(r => r.GetMovieByIdAsync(99))
            .ReturnsAsync(savedMovie);

        // Act
        await _service.AddMovieAsync(dto);

        // Assert: two credits for PersonId=3
        capturedMovie!.Credits.Should().HaveCount(2);
        capturedMovie.Credits.Should().ContainSingle(c => c.PersonId == 3 && c.Role == CreditRole.Cast);
        capturedMovie.Credits.Should().ContainSingle(c => c.PersonId == 3 && c.Role == CreditRole.Director);
    }

    [Fact]
    public async Task AddMovieAsync_WhenRuntimeIsNegative_ReturnsFailure()
    {
        // Arrange: 上映時間が負値の場合はバリデーション失敗となること
        var dto = new MovieCreateDto { OriginalTitle = "Test", Title = "Test", Runtime = -1 };

        // Act
        var result = await _service.AddMovieAsync(dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<ArgumentException>();
        _mockRepo.Verify(r => r.AddMovieAsync(It.IsAny<Movie>()), Times.Never);
    }

    [Fact]
    public async Task UpdateMovieAsync_WhenRuntimeIsNegative_ReturnsFailure()
    {
        // Arrange: 上映時間が負値の場合はバリデーション失敗となること
        var dto = new MovieUpdateDto { Id = 10, OriginalTitle = "Test", Title = "Test", Runtime = -1 };

        // Act
        var result = await _service.UpdateMovieAsync(dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<ArgumentException>();
        _mockRepo.Verify(r => r.UpdateMovieAsync(It.IsAny<Movie>()), Times.Never);
    }

    #endregion

    #region SearchMoviesByTitleAsync - MainImageUrl mapping

    [Fact]
    public async Task SearchMoviesByTitleAsync_WhenMovieHasImages_ReturnsMainImageUrl()
    {
        // Arrange: 画像を持つ映画を用意する
        var movie = new Movie
        {
            Id = 1,
            Title = "テスト映画",
            OriginalTitle = "Test Movie",
            Images = new List<Image>
            {
                new Image { Id = 1, Path = "2024/01/01/image1.jpg" }
            }
        };
        _mockRepo
            .Setup(r => r.SearchMoviesByTitleAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>()))
            .ReturnsAsync(new PagedResult<Movie> { Items = new List<Movie> { movie }, TotalCount = 1 });

        // Act
        var result = await _service.SearchMoviesByTitleAsync("テスト");

        // Assert: MainImageUrl が正しくセットされていること
        result.IsSuccessful.Should().BeTrue();
        var dto = result.Value.Results.Single();
        dto.MainImageUrl.Should().Be("2024/01/01/image1.jpg");
    }

    [Fact]
    public async Task SearchMoviesByTitleAsync_WhenMovieHasNoImages_ReturnsNullMainImageUrl()
    {
        // Arrange: 画像を持たない映画を用意する
        var movie = new Movie
        {
            Id = 2,
            Title = "画像なし映画",
            OriginalTitle = "No Image Movie",
            Images = new List<Image>()
        };
        _mockRepo
            .Setup(r => r.SearchMoviesByTitleAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>()))
            .ReturnsAsync(new PagedResult<Movie> { Items = new List<Movie> { movie }, TotalCount = 1 });

        // Act
        var result = await _service.SearchMoviesByTitleAsync("画像なし");

        // Assert: MainImageUrl が null であること
        result.IsSuccessful.Should().BeTrue();
        var dto = result.Value.Results.Single();
        dto.MainImageUrl.Should().BeNull();
    }

    #endregion

    #region ユーザーコンテキスト付与（Owned / ReviewScore）

    private static readonly Guid TestUserId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private static List<Movie> CreateMovies(params long[] ids) =>
        ids.Select(id => new Movie
        {
            Id = id,
            Title = $"映画{id}",
            OriginalTitle = $"Movie {id}",
            Images = new List<Image>(),
        }).ToList();

    [Fact]
    public async Task GetMoviesAsync_WithUserId_SetsOwnedAndReviewScore()
    {
        // Arrange: 映画1は所有済み・スコア8、映画2は未所有・未評価
        var movies = CreateMovies(1, 2);
        _mockRepo
            .Setup(r => r.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<Guid?>(), It.IsAny<bool>()))
            .ReturnsAsync(new PagedResult<Movie> { Items = movies, TotalCount = 2 });
        _mockOwnershipRepo
            .Setup(r => r.GetOwnedMovieIdsAsync(TestUserId, It.IsAny<IEnumerable<long>>()))
            .ReturnsAsync(new HashSet<long> { 1L });
        _mockReviewRepo
            .Setup(r => r.GetByMovieIdsAsync(TestUserId, It.IsAny<IEnumerable<long>>()))
            .ReturnsAsync(new Dictionary<long, int> { { 1L, 8 } });

        // Act
        var result = await _service.GetMoviesAsync(userId: TestUserId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var dto1 = result.Value.Results.Single(d => d.Id == 1);
        var dto2 = result.Value.Results.Single(d => d.Id == 2);
        dto1.Owned.Should().BeTrue();
        dto1.ReviewScore.Should().Be(8);
        dto2.Owned.Should().BeFalse();
        dto2.ReviewScore.Should().BeNull();
    }

    [Fact]
    public async Task GetMoviesAsync_WithoutUserId_DoesNotQueryUserContext()
    {
        // Arrange
        var movies = CreateMovies(1);
        _mockRepo
            .Setup(r => r.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<Guid?>(), It.IsAny<bool>()))
            .ReturnsAsync(new PagedResult<Movie> { Items = movies, TotalCount = 1 });

        // Act
        var result = await _service.GetMoviesAsync();

        // Assert: ユーザー固有情報は取得されず、既定値のままであること
        result.IsSuccessful.Should().BeTrue();
        var dto = result.Value.Results.Single();
        dto.Owned.Should().BeFalse();
        dto.ReviewScore.Should().BeNull();
        _mockOwnershipRepo.Verify(r => r.GetOwnedMovieIdsAsync(It.IsAny<Guid>(), It.IsAny<IEnumerable<long>>()), Times.Never);
        _mockReviewRepo.Verify(r => r.GetByMovieIdsAsync(It.IsAny<Guid>(), It.IsAny<IEnumerable<long>>()), Times.Never);
    }

    [Fact]
    public async Task GetMoviesAsync_WithOwnedOnly_PassesOwnedOnlyToRepository()
    {
        // Arrange
        _mockRepo
            .Setup(r => r.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), TestUserId, true))
            .ReturnsAsync(new PagedResult<Movie> { Items = new List<Movie>(), TotalCount = 0 });

        // Act
        var result = await _service.GetMoviesAsync(userId: TestUserId, ownedOnly: true);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        _mockRepo.Verify(r => r.GetMoviesAsync(0, 50, null, null, null, null, TestUserId, true), Times.Once);
    }

    [Fact]
    public async Task SearchMoviesByTitleAsync_WithUserId_SetsOwnedAndReviewScore()
    {
        // Arrange
        var movies = CreateMovies(3);
        _mockRepo
            .Setup(r => r.SearchMoviesByTitleAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<bool>()))
            .ReturnsAsync(new PagedResult<Movie> { Items = movies, TotalCount = 1 });
        _mockOwnershipRepo
            .Setup(r => r.GetOwnedMovieIdsAsync(TestUserId, It.IsAny<IEnumerable<long>>()))
            .ReturnsAsync(new HashSet<long> { 3L });
        _mockReviewRepo
            .Setup(r => r.GetByMovieIdsAsync(TestUserId, It.IsAny<IEnumerable<long>>()))
            .ReturnsAsync(new Dictionary<long, int> { { 3L, 10 } });

        // Act
        var result = await _service.SearchMoviesByTitleAsync("映画", userId: TestUserId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var dto = result.Value.Results.Single();
        dto.Owned.Should().BeTrue();
        dto.ReviewScore.Should().Be(10);
    }

    #endregion

    #region GetMovieByIdAsync - キャッシュテスト

    [Fact]
    public async Task GetMovieByIdAsync_WhenCacheHit_ReturnsCachedDtoWithoutHittingRepository()
    {
        // Arrange: キャッシュにデータが存在する場合
        var cachedDto = new MovieDetailDto { Id = 1, Title = "キャッシュ映画", OriginalTitle = "Cached Movie" };
        _mockCache.Setup(c => c.GetByIdAsync(1L)).ReturnsAsync(cachedDto);

        // Act
        var result = await _service.GetMovieByIdAsync(1);

        // Assert: キャッシュから取得されること、リポジトリは呼ばれないこと
        result.IsSuccessful.Should().BeTrue();
        result.Value.Title.Should().Be("キャッシュ映画");
        _mockRepo.Verify(r => r.GetMovieByIdAsync(It.IsAny<long>()), Times.Never);
    }

    [Fact]
    public async Task GetMovieByIdAsync_WhenCacheMiss_HitsRepositoryAndSavesToCache()
    {
        // Arrange: キャッシュにデータが存在しない場合
        var movie = new Movie { Id = 1, Title = "DB映画", OriginalTitle = "DB Movie", Images = new List<Image>() };
        _mockRepo.Setup(r => r.GetMovieByIdAsync(1)).ReturnsAsync(movie);

        // Act
        var result = await _service.GetMovieByIdAsync(1);

        // Assert: リポジトリから取得され、キャッシュに保存されること
        result.IsSuccessful.Should().BeTrue();
        result.Value.Title.Should().Be("DB映画");
        _mockRepo.Verify(r => r.GetMovieByIdAsync(1), Times.Once);
        _mockCache.Verify(c => c.SetByIdAsync(1L, It.IsAny<MovieDetailDto>()), Times.Once);
    }

    [Fact]
    public async Task UpdateMovieAsync_WhenSuccessful_InvalidatesCache()
    {
        // Arrange: 更新後にキャッシュが無効化されること
        var existingMovie = new Movie { Id = 10, Title = "古い映画", OriginalTitle = "Old Movie", Credits = new List<MovieCredit>() };
        var updatedMovie = new Movie { Id = 10, Title = "新しい映画", OriginalTitle = "New Movie", Credits = new List<MovieCredit>() };
        var dto = new MovieUpdateDto { Id = 10, Title = "新しい映画", OriginalTitle = "New Movie" };

        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo.Setup(r => r.UpdateMovieAsync(It.IsAny<Movie>())).ReturnsAsync(updatedMovie);

        // Act
        await _service.UpdateMovieAsync(dto);

        // Assert: キャッシュが削除されること
        _mockCache.Verify(c => c.InvalidateAsync(10L, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
    }

    [Fact]
    public async Task DeleteMovieAsync_WhenSuccessful_InvalidatesCache()
    {
        // Arrange: 削除後にキャッシュが無効化されること
        _mockRepo.Setup(r => r.DeleteMovieAsync(5)).Returns(Task.CompletedTask);

        // Act
        await _service.DeleteMovieAsync(5);

        // Assert: キャッシュが削除されること
        _mockCache.Verify(c => c.InvalidateAsync(5L, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
    }

    [Fact]
    public async Task GetMovieByExternalIdAsync_WhenCacheHit_ReturnsCachedDtoWithoutHittingRepository()
    {
        // Arrange: キャッシュにデータが存在する場合
        var cachedDto = new MovieDetailDto { Id = 42, Title = "外部映画", OriginalTitle = "External Movie" };
        _mockCache.Setup(c => c.GetByExternalIdAsync(ExternalProvider.Tmdb, "12345")).ReturnsAsync(cachedDto);

        // Act
        var result = await _service.GetMovieByExternalIdAsync(ExternalProvider.Tmdb, "12345");

        // Assert: キャッシュから取得されること、リポジトリは呼ばれないこと
        result.IsSuccessful.Should().BeTrue();
        result.Value.Title.Should().Be("外部映画");
        _mockRepo.Verify(r => r.GetMovieByExternalIdAsync(It.IsAny<ExternalProvider>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task GetMovieByExternalIdAsync_WhenCacheMiss_HitsRepositoryAndSavesToCache()
    {
        // Arrange: キャッシュにデータが存在しない場合
        var movie = new Movie { Id = 42, Title = "外部DB映画", OriginalTitle = "External DB Movie", Images = new List<Image>() };
        _mockRepo.Setup(r => r.GetMovieByExternalIdAsync(ExternalProvider.Tmdb, "12345")).ReturnsAsync(movie);

        // Act
        var result = await _service.GetMovieByExternalIdAsync(ExternalProvider.Tmdb, "12345");

        // Assert: リポジトリから取得され、キャッシュに保存されること
        result.IsSuccessful.Should().BeTrue();
        result.Value.Title.Should().Be("外部DB映画");
        _mockRepo.Verify(r => r.GetMovieByExternalIdAsync(ExternalProvider.Tmdb, "12345"), Times.Once);
        _mockCache.Verify(c => c.SetByExternalIdAsync(ExternalProvider.Tmdb, "12345", It.IsAny<MovieDetailDto>()), Times.Once);
    }

    #endregion

    #region UpdateMovieBasicInfoAsync

    private static Movie CreateMovieWithRelations(long id)
    {
        return new Movie
        {
            Id = id,
            Title = "既存邦題",
            OriginalTitle = "Existing Original",
            ReleasedDate = new DateOnly(2020, 5, 10),
            Runtime = 100,
            Overview = "既存の説明",
            Countries = new List<CountryCode> { CountryCode.US },
            Languages = new List<LanguageCode> { LanguageCode.en },
            Credits = new List<MovieCredit>
            {
                new() { MovieId = id, PersonId = 1, Role = CreditRole.Director },
                new() { MovieId = id, PersonId = 2, Role = CreditRole.Cast, CharacterName = "主人公" },
            },
            ExternalIds = new List<ExternalServiceId>
            {
                new() { Id = 100, MovieId = id, Provider = ExternalProvider.Tmdb, ExternalId = "555" },
            },
        };
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenSuccessful_UpdatesBasicInfoWithoutTouchingCreditsAndExternalIds()
    {
        // Arrange: 基本情報のみ更新され、クレジット・外部IDには干渉しないこと
        var existingMovie = CreateMovieWithRelations(10);
        Movie? capturedMovie = null;
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo
            .Setup(r => r.UpdateMovieAsync(It.IsAny<Movie>()))
            .Callback<Movie>(m => capturedMovie = m)
            .ReturnsAsync(existingMovie);

        var dto = new MovieBasicInfoUpdateDto
        {
            Title = "新しい邦題",
            OriginalTitle = "New Original",
            ReleasedDate = new DateOnly(2024, 7, 12),
            Runtime = 142,
            Countries = new List<CountryCode> { CountryCode.GB, CountryCode.US },
            Languages = new List<LanguageCode> { LanguageCode.en, LanguageCode.ja },
            GenreIds = new List<long> { 3, 7 },
            Overview = "新しい説明",
        };

        // Act
        var result = await _service.UpdateMovieBasicInfoAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        capturedMovie!.Title.Should().Be("新しい邦題");
        capturedMovie.OriginalTitle.Should().Be("New Original");
        capturedMovie.ReleasedDate.Should().Be(new DateOnly(2024, 7, 12));
        capturedMovie.Runtime.Should().Be(142);
        capturedMovie.Overview.Should().Be("新しい説明");
        capturedMovie.Countries.Should().BeEquivalentTo(new[] { CountryCode.GB, CountryCode.US });
        capturedMovie.Languages.Should().BeEquivalentTo(new[] { LanguageCode.en, LanguageCode.ja });

        // クレジット・外部IDなどの関連は更新グラフに含めない（DB 上の関連に干渉しない）こと
        capturedMovie.Credits.Should().BeEmpty();
        capturedMovie.ExternalIds.Should().BeEmpty();
        capturedMovie.Images.Should().BeEmpty();
        capturedMovie.Genres.Should().BeEmpty();
        capturedMovie.Series.Should().BeEmpty();
        capturedMovie.Tags.Should().BeEmpty();
        capturedMovie.ProductionCompanies.Should().BeEmpty();

        // ジャンルの関連同期のみが行われ、シリーズ（未指定）・タグの関連には触れないこと
        _mockRepo.Verify(r => r.SetMovieGenresAsync(10, It.Is<IEnumerable<int>>(ids => ids.SequenceEqual(new[] { 3, 7 }))), Times.Once);
        _mockRepo.Verify(r => r.SetMovieSeriesAsync(It.IsAny<long>(), It.IsAny<IEnumerable<int>>()), Times.Never);
        _mockRepo.Verify(r => r.SetMovieTagsAsync(It.IsAny<long>(), It.IsAny<IEnumerable<long>>()), Times.Never);
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenSeriesIdsSpecified_SynchronizesSeries()
    {
        // Arrange: SeriesIds が指定された場合はシリーズ関連を同期すること
        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo.Setup(r => r.UpdateMovieAsync(It.IsAny<Movie>())).ReturnsAsync(existingMovie);

        var dto = new MovieBasicInfoUpdateDto
        {
            Title = "新しい邦題",
            SeriesIds = new List<int> { 4, 9 },
        };

        // Act
        var result = await _service.UpdateMovieBasicInfoAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        _mockRepo.Verify(r => r.SetMovieSeriesAsync(10, It.Is<IEnumerable<int>>(ids => ids.SequenceEqual(new[] { 4, 9 }))), Times.Once);
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenSeriesIdsIsEmpty_ClearsSeriesRelations()
    {
        // Arrange: 空リストはシリーズ関連の全解除として扱うこと（null の未指定とは区別する）
        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo.Setup(r => r.UpdateMovieAsync(It.IsAny<Movie>())).ReturnsAsync(existingMovie);

        var dto = new MovieBasicInfoUpdateDto
        {
            Title = "新しい邦題",
            SeriesIds = new List<int>(),
        };

        // Act
        var result = await _service.UpdateMovieBasicInfoAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        _mockRepo.Verify(r => r.SetMovieSeriesAsync(10, It.Is<IEnumerable<int>>(ids => !ids.Any())), Times.Once);
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenSamePersonHasMultipleCredits_ExcludesCreditsFromUpdateGraph()
    {
        // Arrange: 同一人物が複数のクレジット（兼任）を持つ場合でも、
        // Person の重複インスタンスを Update でアタッチしない（トラッキング競合の回帰防止）
        var person = new Person { Id = 5, Name = "兼任スタッフ" };
        var existingMovie = new Movie
        {
            Id = 10,
            Title = "既存邦題",
            OriginalTitle = "Existing Original",
            Credits = new List<MovieCredit>
            {
                // AsNoTracking 読み込みを模して、同一キーの別インスタンスを持たせる
                new() { MovieId = 10, PersonId = 5, Role = CreditRole.Director, Person = person },
                new() { MovieId = 10, PersonId = 5, Role = CreditRole.Writer, Person = new Person { Id = 5, Name = "兼任スタッフ" } },
            },
        };
        Movie? capturedMovie = null;
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo
            .Setup(r => r.UpdateMovieAsync(It.IsAny<Movie>()))
            .Callback<Movie>(m => capturedMovie = m)
            .ReturnsAsync(existingMovie);

        var dto = new MovieBasicInfoUpdateDto { Title = "新しい邦題" };

        // Act
        var result = await _service.UpdateMovieBasicInfoAsync(10, dto);

        // Assert: 更新グラフにクレジット（および Person）が含まれないこと
        result.IsSuccessful.Should().BeTrue();
        capturedMovie!.Credits.Should().BeEmpty();
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenReleasedDateIsNull_PreservesExistingReleasedDate()
    {
        // Arrange: ReleasedDate が null の場合は既存値を保持すること
        var existingMovie = CreateMovieWithRelations(10);
        var originalDate = existingMovie.ReleasedDate;
        Movie? capturedMovie = null;
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo
            .Setup(r => r.UpdateMovieAsync(It.IsAny<Movie>()))
            .Callback<Movie>(m => capturedMovie = m)
            .ReturnsAsync(existingMovie);

        var dto = new MovieBasicInfoUpdateDto { Title = "新しい邦題", ReleasedDate = null };

        // Act
        var result = await _service.UpdateMovieBasicInfoAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        capturedMovie!.ReleasedDate.Should().Be(originalDate);
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenTitleIsBlank_ReturnsFailure()
    {
        // Arrange: 邦題が空白のみの場合はバリデーション失敗となること
        var dto = new MovieBasicInfoUpdateDto { Title = "   " };

        // Act
        var result = await _service.UpdateMovieBasicInfoAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<ArgumentException>();
        _mockRepo.Verify(r => r.UpdateMovieAsync(It.IsAny<Movie>()), Times.Never);
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenRuntimeIsNegative_ReturnsFailure()
    {
        // Arrange: 上映時間が負値の場合はバリデーション失敗となること
        var dto = new MovieBasicInfoUpdateDto { Title = "タイトル", Runtime = -1 };

        // Act
        var result = await _service.UpdateMovieBasicInfoAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<ArgumentException>();
        _mockRepo.Verify(r => r.UpdateMovieAsync(It.IsAny<Movie>()), Times.Never);
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenMovieNotFound_ReturnsKeyNotFound()
    {
        // Arrange: 存在しない映画IDの場合は KeyNotFoundException を返すこと
        _mockRepo.Setup(r => r.GetMovieByIdAsync(999)).ReturnsAsync((Movie?)null!);

        var dto = new MovieBasicInfoUpdateDto { Title = "タイトル" };

        // Act
        var result = await _service.UpdateMovieBasicInfoAsync(999, dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<KeyNotFoundException>();
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenTagIdsSpecified_SynchronizesTagsWithDuplicatesRemoved()
    {
        // Arrange: 存在する Movie 種別のタグ ID を指定すると、重複を除去して同期すること
        _tagDb.Tags.AddRange(
            new Tag { Id = 1, Name = "Action", Kind = TagKind.Movie },
            new Tag { Id = 2, Name = "Drama", Kind = TagKind.Movie });
        await _tagDb.SaveChangesAsync();

        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo.Setup(r => r.UpdateMovieAsync(It.IsAny<Movie>())).ReturnsAsync(existingMovie);

        var dto = new MovieBasicInfoUpdateDto { Title = "新しい邦題", TagIds = new List<long> { 1, 2, 1 } };

        // Act
        var result = await _service.UpdateMovieBasicInfoAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        _mockRepo.Verify(r => r.SetMovieTagsAsync(10, It.Is<IEnumerable<long>>(ids => ids.OrderBy(i => i).SequenceEqual(new long[] { 1, 2 }))), Times.Once);
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenTagIdsIsEmpty_ClearsTagRelations()
    {
        // Arrange: 空リストはタグ全解除として扱うこと（null の未指定とは区別する）
        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo.Setup(r => r.UpdateMovieAsync(It.IsAny<Movie>())).ReturnsAsync(existingMovie);

        var dto = new MovieBasicInfoUpdateDto { Title = "新しい邦題", TagIds = new List<long>() };

        // Act
        var result = await _service.UpdateMovieBasicInfoAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        _mockRepo.Verify(r => r.SetMovieTagsAsync(10, It.Is<IEnumerable<long>>(ids => !ids.Any())), Times.Once);
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenTagIdDoesNotExist_ReturnsFailureWithoutSaving()
    {
        // Arrange: 存在しないタグ ID が含まれる場合は保存せず失敗を返すこと（KeyNotFoundException 以外の型で 400 に変換されること）
        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);

        var dto = new MovieBasicInfoUpdateDto { Title = "新しい邦題", TagIds = new List<long> { 999 } };

        // Act
        var result = await _service.UpdateMovieBasicInfoAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().NotBeOfType<KeyNotFoundException>();
        _mockRepo.Verify(r => r.UpdateMovieAsync(It.IsAny<Movie>()), Times.Never);
    }

    [Fact]
    public async Task UpdateMovieBasicInfoAsync_WhenTagKindIsPerson_ReturnsFailure()
    {
        // Arrange: Kind = Person のタグ ID を映画に付与しようとすると失敗すること（種別不一致は 400）
        _tagDb.Tags.Add(new Tag { Id = 3, Name = "Veteran", Kind = TagKind.Person });
        await _tagDb.SaveChangesAsync();

        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);

        var dto = new MovieBasicInfoUpdateDto { Title = "新しい邦題", TagIds = new List<long> { 3 } };

        // Act
        var result = await _service.UpdateMovieBasicInfoAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().NotBeOfType<KeyNotFoundException>();
        _mockRepo.Verify(r => r.UpdateMovieAsync(It.IsAny<Movie>()), Times.Never);
    }

    #endregion

    #region AddCreditAsync / RemoveCreditAsync

    [Fact]
    public async Task AddCreditAsync_WhenSuccessful_AddsCreditAndReturnsDetail()
    {
        // Arrange: クレジットが追加され、更新後の詳細が返ること
        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo.Setup(r => r.PersonExistsAsync(42)).ReturnsAsync(true);
        MovieCredit? capturedCredit = null;
        _mockRepo
            .Setup(r => r.AddCreditAsync(It.IsAny<MovieCredit>()))
            .Callback<MovieCredit>(c => capturedCredit = c)
            .Returns(Task.CompletedTask);

        var dto = new MovieCreditInputDto { PersonId = 42, Role = CreditRole.Cinematographer, CharacterName = "" };

        // Act
        var result = await _service.AddCreditAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        capturedCredit!.MovieId.Should().Be(10);
        capturedCredit.PersonId.Should().Be(42);
        capturedCredit.Role.Should().Be(CreditRole.Cinematographer);
        _mockCache.Verify(c => c.InvalidateAsync(10L, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
    }

    [Fact]
    public async Task AddCreditAsync_WhenPersonDoesNotExist_ReturnsFailure()
    {
        // Arrange: 存在しない人物IDの場合はバリデーション失敗となること
        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo.Setup(r => r.PersonExistsAsync(42)).ReturnsAsync(false);

        var dto = new MovieCreditInputDto { PersonId = 42, Role = CreditRole.Director };

        // Act
        var result = await _service.AddCreditAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<ArgumentException>();
        _mockRepo.Verify(r => r.AddCreditAsync(It.IsAny<MovieCredit>()), Times.Never);
    }

    [Fact]
    public async Task AddCreditAsync_WhenCastWithBlankCharacterName_ReturnsFailure()
    {
        // Arrange: Role=Cast で役名が空白のみの場合はバリデーション失敗となること
        var dto = new MovieCreditInputDto { PersonId = 42, Role = CreditRole.Cast, CharacterName = "  " };

        // Act
        var result = await _service.AddCreditAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<ArgumentException>();
        _mockRepo.Verify(r => r.AddCreditAsync(It.IsAny<MovieCredit>()), Times.Never);
    }

    [Fact]
    public async Task AddCreditAsync_WhenDuplicateCredit_ReturnsConflict()
    {
        // Arrange: 同一 (PersonId, Role) のクレジットが既に存在する場合は競合となること
        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo.Setup(r => r.PersonExistsAsync(1)).ReturnsAsync(true);

        var dto = new MovieCreditInputDto { PersonId = 1, Role = CreditRole.Director };

        // Act
        var result = await _service.AddCreditAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<ConflictException>();
        _mockRepo.Verify(r => r.AddCreditAsync(It.IsAny<MovieCredit>()), Times.Never);
    }

    [Fact]
    public async Task AddCreditAsync_WhenMovieNotFound_ReturnsKeyNotFound()
    {
        // Arrange: 存在しない映画IDの場合は KeyNotFoundException を返すこと
        _mockRepo.Setup(r => r.GetMovieByIdAsync(999)).ReturnsAsync((Movie?)null!);

        var dto = new MovieCreditInputDto { PersonId = 42, Role = CreditRole.Director };

        // Act
        var result = await _service.AddCreditAsync(999, dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<KeyNotFoundException>();
    }

    [Fact]
    public async Task RemoveCreditAsync_WhenSuccessful_RemovesCreditAndInvalidatesCache()
    {
        // Arrange: クレジットが削除されキャッシュが無効化されること
        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo.Setup(r => r.RemoveCreditAsync(10, 1, CreditRole.Director)).ReturnsAsync(true);

        // Act
        var result = await _service.RemoveCreditAsync(10, 1, CreditRole.Director);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Should().BeTrue();
        _mockRepo.Verify(r => r.RemoveCreditAsync(10, 1, CreditRole.Director), Times.Once);
        _mockCache.Verify(c => c.InvalidateAsync(10L, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
    }

    [Fact]
    public async Task RemoveCreditAsync_WhenCreditNotFound_ReturnsKeyNotFound()
    {
        // Arrange: 存在しないクレジットを削除しようとした場合は KeyNotFoundException を返すこと
        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo.Setup(r => r.RemoveCreditAsync(10, 99, CreditRole.Editor)).ReturnsAsync(false);

        // Act
        var result = await _service.RemoveCreditAsync(10, 99, CreditRole.Editor);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<KeyNotFoundException>();
    }

    #endregion

    #region AddExternalIdAsync / RemoveExternalIdAsync

    [Fact]
    public async Task AddExternalIdAsync_WhenSuccessful_AddsExternalIdWithGeneratedUrl()
    {
        // Arrange: 外部IDが追加され、URL はバックエンドで生成されること
        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        ExternalServiceId? capturedExternalId = null;
        _mockRepo
            .Setup(r => r.AddExternalIdAsync(It.IsAny<ExternalServiceId>()))
            .Callback<ExternalServiceId>(e => capturedExternalId = e)
            .Returns(Task.CompletedTask);

        var dto = new ExternalServiceIdRegisterDTO { Provider = ExternalProvider.Letterboxd, ExternalId = "the-last-atlantis" };

        // Act
        var result = await _service.AddExternalIdAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        capturedExternalId!.MovieId.Should().Be(10);
        capturedExternalId.Provider.Should().Be(ExternalProvider.Letterboxd);
        capturedExternalId.ExternalId.Should().Be("the-last-atlantis");
        capturedExternalId.Url.Should().NotBeNullOrWhiteSpace();
        _mockCache.Verify(c => c.InvalidateAsync(10L, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
    }

    [Fact]
    public async Task AddExternalIdAsync_WhenExternalIdIsBlank_ReturnsFailure()
    {
        // Arrange: 外部IDが空白のみの場合はバリデーション失敗となること
        var dto = new ExternalServiceIdRegisterDTO { Provider = ExternalProvider.Tmdb, ExternalId = "   " };

        // Act
        var result = await _service.AddExternalIdAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<ArgumentException>();
        _mockRepo.Verify(r => r.AddExternalIdAsync(It.IsAny<ExternalServiceId>()), Times.Never);
    }

    [Fact]
    public async Task AddExternalIdAsync_WhenSameProviderAlreadyRegistered_ReturnsConflict()
    {
        // Arrange: 同一プロバイダーの外部IDが既に登録されている場合は競合となること
        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);

        var dto = new ExternalServiceIdRegisterDTO { Provider = ExternalProvider.Tmdb, ExternalId = "999" };

        // Act
        var result = await _service.AddExternalIdAsync(10, dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<ConflictException>();
        _mockRepo.Verify(r => r.AddExternalIdAsync(It.IsAny<ExternalServiceId>()), Times.Never);
    }

    [Fact]
    public async Task RemoveExternalIdAsync_WhenSuccessful_RemovesExternalIdAndInvalidatesCache()
    {
        // Arrange: 外部IDが削除されキャッシュが無効化されること
        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);
        _mockRepo.Setup(r => r.RemoveExternalIdAsync(10, 100)).ReturnsAsync(true);

        // Act
        var result = await _service.RemoveExternalIdAsync(10, 100);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Should().BeTrue();
        _mockRepo.Verify(r => r.RemoveExternalIdAsync(10, 100), Times.Once);
        _mockCache.Verify(c => c.InvalidateAsync(10L, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
    }

    [Fact]
    public async Task RemoveExternalIdAsync_WhenExternalIdNotLinkedToMovie_ReturnsKeyNotFound()
    {
        // Arrange: 当該映画に紐付かない外部IDを削除しようとした場合は KeyNotFoundException を返すこと
        var existingMovie = CreateMovieWithRelations(10);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(10)).ReturnsAsync(existingMovie);

        // Act: 外部ID 999 は映画10に紐付いていない
        var result = await _service.RemoveExternalIdAsync(10, 999);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<KeyNotFoundException>();
        _mockRepo.Verify(r => r.RemoveExternalIdAsync(It.IsAny<long>(), It.IsAny<long>()), Times.Never);
    }

    #endregion

    #region TMDB レビュースコア - 一覧取得

    private static Movie CreateMovieWithTmdbScore(long id, decimal? score, int voteCount)
    {
        var movie = new Movie
        {
            Id = id,
            Title = $"映画{id}",
            OriginalTitle = $"Movie {id}",
            Images = new List<Image>(),
        };

        if (score is not null)
        {
            movie.ExternalReviewScores.Add(new MovieReviewScore
            {
                MovieId = id,
                Provider = ExternalProvider.Tmdb,
                Score = score.Value,
                VoteCount = voteCount,
                FetchedAt = new DateTime(2026, 8, 15, 0, 0, 0, DateTimeKind.Utc)
            });
        }

        return movie;
    }

    private void SetupMoviesRepository(params Movie[] movies)
    {
        _mockRepo
            .Setup(r => r.GetMoviesAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<int?>(), It.IsAny<Guid?>(), It.IsAny<bool>()))
            .ReturnsAsync(new PagedResult<Movie> { Items = movies.ToList(), TotalCount = movies.Length });
    }

    [Fact]
    public async Task GetMoviesAsync_はTMDBスコアを設定する()
    {
        // Arrange
        SetupMoviesRepository(CreateMovieWithTmdbScore(1, 8.50m, 11234));

        // Act
        var result = await _service.GetMoviesAsync();

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Results.Single().TmdbReviewScore.Should().Be(8.50m);
    }

    [Fact]
    public async Task GetMoviesAsync_はスコア行がない場合にnullを設定する()
    {
        // Arrange
        SetupMoviesRepository(CreateMovieWithTmdbScore(1, null, 0));

        // Act
        var result = await _service.GetMoviesAsync();

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Results.Single().TmdbReviewScore.Should().BeNull();
    }

    [Fact]
    public async Task GetMoviesAsync_は投票数0の場合にnullを設定する()
    {
        // Arrange
        SetupMoviesRepository(CreateMovieWithTmdbScore(1, 0m, 0));

        // Act
        var result = await _service.GetMoviesAsync();

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Results.Single().TmdbReviewScore.Should().BeNull();
    }

    [Fact]
    public async Task GetMoviesAsync_はTMDBスコア追加後もマイ評価と所有状態を維持する()
    {
        // Arrange: TMDB スコアの追加でユーザー固有情報が壊れていないことを確認する
        SetupMoviesRepository(CreateMovieWithTmdbScore(1, 8.50m, 11234));
        _mockOwnershipRepo
            .Setup(r => r.GetOwnedMovieIdsAsync(TestUserId, It.IsAny<IEnumerable<long>>()))
            .ReturnsAsync(new HashSet<long> { 1L });
        _mockReviewRepo
            .Setup(r => r.GetByMovieIdsAsync(TestUserId, It.IsAny<IEnumerable<long>>()))
            .ReturnsAsync(new Dictionary<long, int> { { 1L, 7 } });

        // Act
        var result = await _service.GetMoviesAsync(userId: TestUserId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var dto = result.Value.Results.Single();
        dto.TmdbReviewScore.Should().Be(8.50m);
        dto.ReviewScore.Should().Be(7);
        dto.Owned.Should().BeTrue();
    }

    #endregion

    #region TMDB レビュースコア - 詳細取得

    private static MovieReviewScore CreateTmdbScore(long movieId, decimal score, int voteCount) => new()
    {
        MovieId = movieId,
        Provider = ExternalProvider.Tmdb,
        Score = score,
        VoteCount = voteCount,
        FetchedAt = new DateTime(2026, 8, 15, 0, 0, 0, DateTimeKind.Utc)
    };

    [Fact]
    public async Task GetMovieByIdAsync_はTMDBスコアと投票数を設定する()
    {
        // Arrange
        var movie = new Movie
        {
            Id = 1,
            Title = "映画",
            OriginalTitle = "Movie",
            ExternalReviewScores = new List<MovieReviewScore> { CreateTmdbScore(1, 8.44m, 30234) }
        };
        _mockRepo.Setup(r => r.GetMovieByIdAsync(1)).ReturnsAsync(movie);

        // Act
        var result = await _service.GetMovieByIdAsync(1);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.TmdbReviewScore.Should().Be(8.44m);
        result.Value.TmdbVoteCount.Should().Be(30234);
    }

    [Fact]
    public async Task GetMovieByIdAsync_はスコア行がない場合に両方nullを返す()
    {
        // Arrange
        var movie = new Movie { Id = 1, Title = "映画", OriginalTitle = "Movie" };
        _mockRepo.Setup(r => r.GetMovieByIdAsync(1)).ReturnsAsync(movie);

        // Act
        var result = await _service.GetMovieByIdAsync(1);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.TmdbReviewScore.Should().BeNull();
        result.Value.TmdbVoteCount.Should().BeNull();
    }

    [Fact]
    public async Task GetMovieByIdAsync_は投票数0の場合に両方nullを返す()
    {
        // Arrange
        var movie = new Movie
        {
            Id = 1,
            Title = "映画",
            OriginalTitle = "Movie",
            ExternalReviewScores = new List<MovieReviewScore> { CreateTmdbScore(1, 0m, 0) }
        };
        _mockRepo.Setup(r => r.GetMovieByIdAsync(1)).ReturnsAsync(movie);

        // Act
        var result = await _service.GetMovieByIdAsync(1);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.TmdbReviewScore.Should().BeNull();
        result.Value.TmdbVoteCount.Should().BeNull();
    }

    [Fact]
    public async Task GetMovieByExternalIdAsync_もTMDBスコアと投票数を設定する()
    {
        // Arrange: 外部ID 指定の取得経路でもスコアが設定されること
        var movie = new Movie
        {
            Id = 42,
            Title = "映画",
            OriginalTitle = "Movie",
            ExternalReviewScores = new List<MovieReviewScore> { CreateTmdbScore(42, 7.25m, 500) }
        };
        _mockRepo.Setup(r => r.GetMovieByExternalIdAsync(ExternalProvider.Tmdb, "12345")).ReturnsAsync(movie);

        // Act
        var result = await _service.GetMovieByExternalIdAsync(ExternalProvider.Tmdb, "12345");

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.TmdbReviewScore.Should().Be(7.25m);
        result.Value.TmdbVoteCount.Should().Be(500);
    }

    #endregion

    #region IMDb レビュースコア - 詳細取得

    private static MovieReviewScore CreateImdbScore(long movieId, decimal score, int voteCount) => new()
    {
        MovieId = movieId,
        Provider = ExternalProvider.Imdb,
        Score = score,
        VoteCount = voteCount,
        FetchedAt = new DateTime(2026, 8, 16, 0, 0, 0, DateTimeKind.Utc)
    };

    [Fact]
    public async Task GetMovieByIdAsync_はIMDbスコアと投票数を設定する()
    {
        // Arrange
        var movie = new Movie
        {
            Id = 1,
            Title = "映画",
            OriginalTitle = "Movie",
            ExternalReviewScores = new List<MovieReviewScore> { CreateImdbScore(1, 9.30m, 2845123) }
        };
        _mockRepo.Setup(r => r.GetMovieByIdAsync(1)).ReturnsAsync(movie);

        // Act
        var result = await _service.GetMovieByIdAsync(1);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.ImdbReviewScore.Should().Be(9.30m);
        result.Value.ImdbVoteCount.Should().Be(2845123);
    }

    [Fact]
    public async Task GetMovieByIdAsync_はTMDBとIMDbの両方のスコアを設定する()
    {
        // Arrange: 提供元ごとに独立して設定されること
        var movie = new Movie
        {
            Id = 1,
            Title = "映画",
            OriginalTitle = "Movie",
            ExternalReviewScores = new List<MovieReviewScore>
            {
                CreateTmdbScore(1, 8.44m, 30234),
                CreateImdbScore(1, 9.30m, 2845123)
            }
        };
        _mockRepo.Setup(r => r.GetMovieByIdAsync(1)).ReturnsAsync(movie);

        // Act
        var result = await _service.GetMovieByIdAsync(1);

        // Assert
        result.Value.TmdbReviewScore.Should().Be(8.44m);
        result.Value.TmdbVoteCount.Should().Be(30234);
        result.Value.ImdbReviewScore.Should().Be(9.30m);
        result.Value.ImdbVoteCount.Should().Be(2845123);
    }

    [Fact]
    public async Task GetMovieByIdAsync_はIMDbの行がない場合に両方nullを返す()
    {
        // Arrange: TMDB のみ取得済みでも IMDb 側は null のままとする
        var movie = new Movie
        {
            Id = 1,
            Title = "映画",
            OriginalTitle = "Movie",
            ExternalReviewScores = new List<MovieReviewScore> { CreateTmdbScore(1, 8.44m, 30234) }
        };
        _mockRepo.Setup(r => r.GetMovieByIdAsync(1)).ReturnsAsync(movie);

        // Act
        var result = await _service.GetMovieByIdAsync(1);

        // Assert
        result.Value.ImdbReviewScore.Should().BeNull();
        result.Value.ImdbVoteCount.Should().BeNull();
    }

    [Fact]
    public async Task GetMovieByIdAsync_はIMDbの投票数0の場合に両方nullを返す()
    {
        // Arrange
        var movie = new Movie
        {
            Id = 1,
            Title = "映画",
            OriginalTitle = "Movie",
            ExternalReviewScores = new List<MovieReviewScore> { CreateImdbScore(1, 0m, 0) }
        };
        _mockRepo.Setup(r => r.GetMovieByIdAsync(1)).ReturnsAsync(movie);

        // Act
        var result = await _service.GetMovieByIdAsync(1);

        // Assert
        result.Value.ImdbReviewScore.Should().BeNull();
        result.Value.ImdbVoteCount.Should().BeNull();
    }

    [Fact]
    public async Task GetMoviesAsync_は一覧にIMDbスコアを含めない()
    {
        // Arrange: 一覧では IMDb スコアを公開しない
        SetupMoviesRepository(CreateMovieWithTmdbScore(1, 8.50m, 11234));

        // Act
        var result = await _service.GetMoviesAsync(1, 20, null);

        // Assert: MovieSummaryDto に IMDb のプロパティが存在しないことを型で保証する
        result.IsSuccessful.Should().BeTrue();
        typeof(MovieSummaryDto).GetProperty("ImdbReviewScore").Should().BeNull();
    }

    #endregion

    #region 配信情報（詳細 DTO）

    private static MovieWatchProvider CreateWatchProvider(
        string offerType,
        int providerId,
        string name = "サービス",
        string? logoPath = "/logo.jpg",
        int displayPriority = 0)
        => new()
        {
            MovieId = 1,
            OfferType = offerType,
            TmdbProviderId = providerId,
            ProviderName = name,
            LogoPath = logoPath,
            DisplayPriority = displayPriority,
        };

    private void SetupMovieWithWatchProviders(string? watchPageUrl, params MovieWatchProvider[] providers)
    {
        var movie = new Movie
        {
            Id = 1,
            Title = "映画",
            OriginalTitle = "Movie",
            WatchProviders = providers.ToList(),
        };

        if (watchPageUrl is not null || providers.Length > 0)
        {
            movie.WatchProviderState = new MovieWatchProviderState
            {
                MovieId = 1,
                FetchedAt = new DateTime(2026, 8, 16, 0, 0, 0, DateTimeKind.Utc),
                AttemptedAt = new DateTime(2026, 8, 16, 0, 0, 0, DateTimeKind.Utc),
                WatchPageUrl = watchPageUrl,
            };
        }

        _mockRepo.Setup(r => r.GetMovieByIdAsync(1)).ReturnsAsync(movie);
    }

    [Fact]
    public async Task GetMovieByIdAsync_は配信情報を提供形態ごとに整列して返す()
    {
        // Arrange: 応答順に依存せず、既定順とグループ内の整列規則が適用されること
        SetupMovieWithWatchProviders(
            "https://www.themoviedb.org/movie/550/watch?locale=JP",
            CreateWatchProvider("buy", 10, "Amazon Video"),
            CreateWatchProvider("flatrate", 84, "U-NEXT", displayPriority: 6),
            CreateWatchProvider("flatrate", 8, "Netflix", displayPriority: 0),
            CreateWatchProvider("rent", 10, "Amazon Video"));

        // Act
        var result = await _service.GetMovieByIdAsync(1);

        // Assert
        var groups = result.Value.WatchProviders;
        groups.Select(g => g.OfferType).Should().Equal("flatrate", "rent", "buy");
        groups[0].Label.Should().Be("定額見放題");
        groups[0].Providers.Select(p => p.ProviderId).Should().Equal(8, 84);
        groups[0].Providers[0].LogoUrl.Should().Be("https://image.tmdb.org/t/p/original/logo.jpg");
        result.Value.WatchPageUrl.Should().Be("https://www.themoviedb.org/movie/550/watch?locale=JP");
    }

    [Fact]
    public async Task GetMovieByIdAsync_は該当のない提供形態のグループを生成しない()
    {
        SetupMovieWithWatchProviders(null, CreateWatchProvider("flatrate", 8, "Netflix"));

        var result = await _service.GetMovieByIdAsync(1);

        result.Value.WatchProviders.Should().ContainSingle();
        result.Value.WatchProviders[0].OfferType.Should().Be("flatrate");
    }

    [Fact]
    public async Task GetMovieByIdAsync_は未知の提供形態を末尾にキー名のラベルで返す()
    {
        SetupMovieWithWatchProviders(
            null,
            CreateWatchProvider("flatrate_and_buy", 2, "その他"),
            CreateWatchProvider("buy", 10, "Amazon Video"));

        var result = await _service.GetMovieByIdAsync(1);

        var groups = result.Value.WatchProviders;
        groups.Select(g => g.OfferType).Should().Equal("buy", "flatrate_and_buy");
        groups[1].Label.Should().Be("flatrate_and_buy");
    }

    [Fact]
    public async Task GetMovieByIdAsync_はロゴパスがない配信サービスのロゴURLをnullにする()
    {
        SetupMovieWithWatchProviders(null, CreateWatchProvider("flatrate", 8, "Netflix", logoPath: null));

        var result = await _service.GetMovieByIdAsync(1);

        result.Value.WatchProviders[0].Providers[0].LogoUrl.Should().BeNull();
    }

    [Fact]
    public async Task GetMovieByIdAsync_は配信情報が未取得なら空配列とnullを返す()
    {
        SetupMovieWithWatchProviders(null);

        var result = await _service.GetMovieByIdAsync(1);

        result.IsSuccessful.Should().BeTrue();
        result.Value.WatchProviders.Should().BeEmpty();
        result.Value.WatchPageUrl.Should().BeNull();
    }

    #endregion

    #region 登録時の配信情報取得

    private void SetupAddMovieRepository(long addedId)
    {
        var added = new Movie { Id = addedId, Title = "映画", OriginalTitle = "Movie" };
        _mockRepo.Setup(r => r.AddMovieAsync(It.IsAny<Movie>())).ReturnsAsync(added);
        _mockRepo.Setup(r => r.GetMovieByIdAsync(addedId)).ReturnsAsync(added);
    }

    /// <summary>API の周期実行を止めても、登録時取得の設定に従ってキューへ投入する。</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task AddMovieAsync_EnqueuesWatchProviderFetchAccordingToRegistrationSettings(
        bool enabled, bool runOnRegistration)
    {
        _watchProviderOptions.Enabled = enabled;
        _watchProviderOptions.PollingEnabled = false;
        _watchProviderOptions.RunOnStartup = false;
        _watchProviderOptions.RunOnRegistration = runOnRegistration;
        SetupAddMovieRepository(42);

        var result = await _service.AddMovieAsync(new MovieCreateDto { Title = "映画", OriginalTitle = "Movie" });

        result.IsSuccessful.Should().BeTrue();
        _mockWatchProviderQueue.Verify(q => q.TryEnqueue(42), enabled && runOnRegistration ? Times.Once() : Times.Never());
    }

    [Fact]
    public async Task AddMovieAsync_はキューへの投入が失敗しても登録を成功させる()
    {
        _mockWatchProviderQueue.Setup(q => q.TryEnqueue(It.IsAny<long>()))
            .Throws(new InvalidOperationException("キューが利用できません。"));
        SetupAddMovieRepository(42);

        var result = await _service.AddMovieAsync(new MovieCreateDto { Title = "映画", OriginalTitle = "Movie" });

        result.IsSuccessful.Should().BeTrue();
        result.Value.Id.Should().Be(42);
    }

    #endregion

    #region GetMovieCoreDetailAsync Tests

    [Fact]
    public async Task GetMovieCoreDetailAsync_WhenMovieExists_ReturnsMovieDetailDto()
    {
        // Arrange
        var movie = new Movie { Id = 5, Title = "コア詳細テスト", OriginalTitle = "Core Detail Test", Images = new List<Image>() };
        _mockRepo.Setup(r => r.GetMovieCoreByIdAsync(5)).ReturnsAsync(movie);

        // Act
        var result = await _service.GetMovieCoreDetailAsync(5);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Id.Should().Be(5);
        result.Value.Title.Should().Be("コア詳細テスト");
        _mockRepo.Verify(r => r.GetMovieCoreByIdAsync(5), Times.Once);
    }

    [Fact]
    public async Task GetMovieCoreDetailAsync_WhenMovieNotFound_ReturnsKeyNotFoundException()
    {
        // Arrange: リポジトリが null を返す場合は KeyNotFoundException を返す
        _mockRepo.Setup(r => r.GetMovieCoreByIdAsync(999)).ReturnsAsync((Movie?)null!);

        // Act
        var result = await _service.GetMovieCoreDetailAsync(999);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<KeyNotFoundException>();
    }

    #endregion

    #region GetMovieReviewScoresAsync Tests

    [Fact]
    public async Task GetMovieReviewScoresAsync_WhenMovieHasScores_ReturnsScoresDto()
    {
        // Arrange
        var scores = new List<MovieReviewScore>
        {
            new() { MovieId = 1, Provider = ExternalProvider.Tmdb, Score = 8.44m, VoteCount = 30234, FetchedAt = DateTime.UtcNow },
            new() { MovieId = 1, Provider = ExternalProvider.Imdb, Score = 9.30m, VoteCount = 2845123, FetchedAt = DateTime.UtcNow },
        };
        _mockRepo.Setup(r => r.GetMovieReviewScoresByIdAsync(1)).ReturnsAsync(scores);

        // Act
        var result = await _service.GetMovieReviewScoresAsync(1);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.TmdbReviewScore.Should().Be(8.44m);
        result.Value.TmdbVoteCount.Should().Be(30234);
        result.Value.ImdbReviewScore.Should().Be(9.30m);
        result.Value.ImdbVoteCount.Should().Be(2845123);
    }

    [Fact]
    public async Task GetMovieReviewScoresAsync_WhenRepositoryThrows_ReturnsFailure()
    {
        // Arrange: 存在しない映画 ID でリポジトリが例外をスローする場合
        _mockRepo.Setup(r => r.GetMovieReviewScoresByIdAsync(999))
            .ThrowsAsync(new InvalidOperationException("指定された映画は存在しません。"));

        // Act
        var result = await _service.GetMovieReviewScoresAsync(999);

        // Assert: 例外はスローされず、失敗 Result として返ること
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<InvalidOperationException>();
    }

    #endregion

    #region GetMovieWatchProvidersAsync Tests

    [Fact]
    public async Task GetMovieWatchProvidersAsync_WhenMovieHasProviders_ReturnsWatchProvidersDto()
    {
        // Arrange
        var snapshot = new MovieWatchProviderSnapshot
        {
            WatchProviders = new List<MovieWatchProvider>
            {
                new() { MovieId = 1, OfferType = "flatrate", TmdbProviderId = 8, ProviderName = "Netflix", LogoPath = "/logo.jpg" },
            },
            WatchProviderState = new MovieWatchProviderState
            {
                MovieId = 1,
                WatchPageUrl = "https://www.themoviedb.org/movie/550/watch?locale=JP",
                AttemptedAt = DateTime.UtcNow,
            },
        };
        _mockRepo.Setup(r => r.GetMovieWatchProvidersByIdAsync(1)).ReturnsAsync(snapshot);

        // Act
        var result = await _service.GetMovieWatchProvidersAsync(1);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.WatchProviders.Should().ContainSingle();
        result.Value.WatchPageUrl.Should().Be("https://www.themoviedb.org/movie/550/watch?locale=JP");
    }

    [Fact]
    public async Task GetMovieWatchProvidersAsync_WhenRepositoryThrows_ReturnsFailure()
    {
        // Arrange: 存在しない映画 ID でリポジトリが例外をスローする場合
        _mockRepo.Setup(r => r.GetMovieWatchProvidersByIdAsync(999))
            .ThrowsAsync(new InvalidOperationException("指定された映画は存在しません。"));

        // Act
        var result = await _service.GetMovieWatchProvidersAsync(999);

        // Assert: 例外はスローされず、失敗 Result として返ること
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<InvalidOperationException>();
    }

    #endregion
}
