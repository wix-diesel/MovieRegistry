using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.FileStorage;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.Enums;

namespace MovieCollector.Tests.Services;

public class PersonsServiceTests
{
    private readonly Mock<ILogger<PersonsService>> _mockLogger;
    private readonly Mock<IPersonsRepository> _mockRepo;
    private readonly Mock<IPersonCacheService> _mockCache;
    private readonly MovieDbContext _tagDb;
    private readonly TagRepository _tagRepository;
    private readonly PersonsService _service;

    public PersonsServiceTests()
    {
        _mockLogger = new Mock<ILogger<PersonsService>>();
        _mockRepo = new Mock<IPersonsRepository>();
        _mockCache = new Mock<IPersonCacheService>();

        // キャッシュミスを返すようにモックを設定する
        _mockCache.Setup(c => c.GetByIdAsync(It.IsAny<long>()))
            .ReturnsAsync((PersonDetailDto?)null);
        _mockCache.Setup(c => c.GetByExternalIdAsync(It.IsAny<ExternalProvider>(), It.IsAny<string>()))
            .ReturnsAsync((PersonDetailDto?)null);
        _mockCache.Setup(c => c.SetByIdAsync(It.IsAny<long>(), It.IsAny<PersonDetailDto>()))
            .Returns(Task.CompletedTask);
        _mockCache.Setup(c => c.SetByExternalIdAsync(It.IsAny<ExternalProvider>(), It.IsAny<string>(), It.IsAny<PersonDetailDto>()))
            .Returns(Task.CompletedTask);
        _mockCache.Setup(c => c.InvalidateAsync(It.IsAny<long>(), It.IsAny<IEnumerable<ExternalServiceId>>()))
            .Returns(Task.CompletedTask);

        var options = new DbContextOptionsBuilder<MovieDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _tagDb = new MovieDbContext(options);
        _tagRepository = new TagRepository(NullLogger<TagRepository>.Instance, _tagDb);

        _service = new PersonsService(_mockLogger.Object, _mockRepo.Object, new PersonMapper(), _mockCache.Object, _tagRepository);
    }

    #region GetPersonByIdAsync - Biography tests

    [Fact]
    public async Task GetPersonByIdAsync_WhenPersonHasBiography_ReturnsBiographyInDto()
    {
        // Arrange
        var personId = 1L;
        var person = new Person
        {
            Id = personId,
            Name = "Tom Hanks",
            EnglishName = "Tom Hanks",
            Biography = "Thomas Jeffrey Hanks is an American actor and filmmaker.",
            Images = new List<Image>(),
            ExternalIds = new List<ExternalServiceId>()
        };
        _mockRepo.Setup(r => r.GetPersonByIdAsync(personId)).ReturnsAsync(person);

        // Act
        var result = await _service.GetPersonByIdAsync(personId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Biography.Should().Be("Thomas Jeffrey Hanks is an American actor and filmmaker.");
    }

    [Fact]
    public async Task GetPersonByIdAsync_WhenPersonHasEmptyBiography_ReturnsEmptyBiographyInDto()
    {
        // Arrange
        var personId = 2L;
        var person = new Person
        {
            Id = personId,
            Name = "Unknown Actor",
            EnglishName = "Unknown Actor",
            Biography = string.Empty,
            Images = new List<Image>(),
            ExternalIds = new List<ExternalServiceId>()
        };
        _mockRepo.Setup(r => r.GetPersonByIdAsync(personId)).ReturnsAsync(person);

        // Act
        var result = await _service.GetPersonByIdAsync(personId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Biography.Should().BeEmpty();
    }

    #endregion

    #region AddPersonAsync - Biography tests

    [Fact]
    public async Task AddPersonAsync_WhenDtoHasBiography_SavesAndReturnsBiography()
    {
        // Arrange
        var dto = new PersonRegisterDto
        {
            Name = "Tom Hanks",
            Biography = "Thomas Jeffrey Hanks is an American actor and filmmaker."
        };
        var savedPerson = new Person
        {
            Id = 1,
            Name = "Tom Hanks",
            Biography = "Thomas Jeffrey Hanks is an American actor and filmmaker.",
            Images = new List<Image>(),
            ExternalIds = new List<ExternalServiceId>()
        };
        _mockRepo.Setup(r => r.AddPersonAsync(It.IsAny<Person>())).ReturnsAsync(savedPerson);

        // Act
        var result = await _service.AddPersonAsync(dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Biography.Should().Be("Thomas Jeffrey Hanks is an American actor and filmmaker.");
        _mockRepo.Verify(r => r.AddPersonAsync(It.Is<Person>(p => p.Biography == dto.Biography)), Times.Once);
    }

    #endregion

    #region AddPersonsAsync tests

    [Fact]
    public async Task AddPersonsAsync_WhenDtosAreValid_ReturnsCreatedPersons()
    {
        // Arrange
        var dtos = new List<PersonRegisterDto>
        {
            new() { Name = "Actor One", Biography = "Bio one." },
            new() { Name = "Actor Two", Biography = "Bio two." }
        };
        var savedPersons = new List<Person>
        {
            new() { Id = 1, Name = "Actor One", Biography = "Bio one.", Images = new List<Image>(), ExternalIds = new List<ExternalServiceId>() },
            new() { Id = 2, Name = "Actor Two", Biography = "Bio two.", Images = new List<Image>(), ExternalIds = new List<ExternalServiceId>() }
        };
        _mockRepo.Setup(r => r.AddPersonsAsync(It.IsAny<IEnumerable<Person>>())).ReturnsAsync(savedPersons);

        // Act
        var result = await _service.AddPersonsAsync(dtos);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Should().HaveCount(2);
        result.Value[0].Name.Should().Be("Actor One");
        result.Value[1].Name.Should().Be("Actor Two");
        _mockRepo.Verify(r => r.AddPersonsAsync(It.Is<IEnumerable<Person>>(p => p.Count() == 2)), Times.Once);
    }

    [Fact]
    public async Task AddPersonsAsync_WhenDtosIsNull_ReturnsFailure()
    {
        // Act
        var result = await _service.AddPersonsAsync(null!);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<ArgumentException>();
        _mockRepo.Verify(r => r.AddPersonsAsync(It.IsAny<IEnumerable<Person>>()), Times.Never);
    }

    [Fact]
    public async Task AddPersonsAsync_WhenDtosIsEmpty_ReturnsFailure()
    {
        // Act
        var result = await _service.AddPersonsAsync(new List<PersonRegisterDto>());

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<ArgumentException>();
        _mockRepo.Verify(r => r.AddPersonsAsync(It.IsAny<IEnumerable<Person>>()), Times.Never);
    }

    [Fact]
    public async Task AddPersonsAsync_WhenRepositoryThrows_ReturnsFailure()
    {
        // Arrange
        var dtos = new List<PersonRegisterDto> { new() { Name = "Actor One" } };
        var exception = new Exception("Database error");
        _mockRepo.Setup(r => r.AddPersonsAsync(It.IsAny<IEnumerable<Person>>())).ThrowsAsync(exception);

        // Act
        var result = await _service.AddPersonsAsync(dtos);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().Be(exception);
    }

    #endregion

    #region UpdatePersonAsync - Biography tests

    [Fact]
    public async Task UpdatePersonAsync_WhenDtoHasBiography_SavesAndReturnsBiography()
    {
        // Arrange
        var dto = new PersonUpdateDto
        {
            Id = 1,
            Name = "Tom Hanks",
            Biography = "Updated biography text."
        };
        var updatedPerson = new Person
        {
            Id = 1,
            Name = "Tom Hanks",
            Biography = "Updated biography text.",
            Images = new List<Image>(),
            ExternalIds = new List<ExternalServiceId>()
        };
        _mockRepo.Setup(r => r.UpdatePersonAsync(It.IsAny<Person>())).ReturnsAsync(updatedPerson);

        // Act
        var result = await _service.UpdatePersonAsync(dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Biography.Should().Be("Updated biography text.");
        _mockRepo.Verify(r => r.UpdatePersonAsync(It.Is<Person>(p => p.Biography == dto.Biography)), Times.Once);
    }

    #endregion

    #region UpdatePersonAsync - TagIds tests

    [Fact]
    public async Task UpdatePersonAsync_WhenTagIdsIsNull_DoesNotSynchronizeTags()
    {
        // Arrange: TagIds 未指定（null）の場合は既存のタグ割り当てを保持し、同期処理を呼ばないこと
        var dto = new PersonUpdateDto { Id = 1, Name = "Tom Hanks" };
        var updatedPerson = new Person { Id = 1, Name = "Tom Hanks", Images = new List<Image>(), ExternalIds = new List<ExternalServiceId>() };
        _mockRepo.Setup(r => r.UpdatePersonAsync(It.IsAny<Person>())).ReturnsAsync(updatedPerson);

        // Act
        var result = await _service.UpdatePersonAsync(dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        _mockRepo.Verify(r => r.SetPersonTagsAsync(It.IsAny<long>(), It.IsAny<IEnumerable<long>>()), Times.Never);
    }

    [Fact]
    public async Task UpdatePersonAsync_WhenTagIdsSpecified_SynchronizesTagsWithDuplicatesRemoved()
    {
        // Arrange: 存在する Person 種別のタグ ID を指定すると、重複を除去して同期すること
        _tagDb.Tags.AddRange(
            new Tag { Id = 1, Name = "Veteran", Kind = TagKind.Person },
            new Tag { Id = 2, Name = "Newcomer", Kind = TagKind.Person });
        await _tagDb.SaveChangesAsync();

        var dto = new PersonUpdateDto { Id = 1, Name = "Tom Hanks", TagIds = new List<long> { 1, 2, 1 } };
        var updatedPerson = new Person { Id = 1, Name = "Tom Hanks", Images = new List<Image>(), ExternalIds = new List<ExternalServiceId>() };
        _mockRepo.Setup(r => r.UpdatePersonAsync(It.IsAny<Person>())).ReturnsAsync(updatedPerson);
        _mockRepo.Setup(r => r.GetPersonByIdAsync(1)).ReturnsAsync(updatedPerson);

        // Act
        var result = await _service.UpdatePersonAsync(dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        _mockRepo.Verify(r => r.SetPersonTagsAsync(1, It.Is<IEnumerable<long>>(ids => ids.OrderBy(i => i).SequenceEqual(new long[] { 1, 2 }))), Times.Once);
    }

    [Fact]
    public async Task UpdatePersonAsync_WhenTagIdsIsEmpty_ClearsTagRelations()
    {
        // Arrange: 空リストはタグ全解除として扱うこと（null の未指定とは区別する）
        var dto = new PersonUpdateDto { Id = 1, Name = "Tom Hanks", TagIds = new List<long>() };
        var updatedPerson = new Person { Id = 1, Name = "Tom Hanks", Images = new List<Image>(), ExternalIds = new List<ExternalServiceId>() };
        _mockRepo.Setup(r => r.UpdatePersonAsync(It.IsAny<Person>())).ReturnsAsync(updatedPerson);
        _mockRepo.Setup(r => r.GetPersonByIdAsync(1)).ReturnsAsync(updatedPerson);

        // Act
        var result = await _service.UpdatePersonAsync(dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        _mockRepo.Verify(r => r.SetPersonTagsAsync(1, It.Is<IEnumerable<long>>(ids => !ids.Any())), Times.Once);
    }

    [Fact]
    public async Task UpdatePersonAsync_WhenTagIdDoesNotExist_ReturnsFailureWithoutSaving()
    {
        // Arrange: 存在しないタグ ID が含まれる場合は保存せず失敗を返すこと（KeyNotFoundException 以外の型で 400 に変換されること）
        var dto = new PersonUpdateDto { Id = 1, Name = "Tom Hanks", TagIds = new List<long> { 999 } };

        // Act
        var result = await _service.UpdatePersonAsync(dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().NotBeOfType<KeyNotFoundException>();
        _mockRepo.Verify(r => r.UpdatePersonAsync(It.IsAny<Person>()), Times.Never);
    }

    [Fact]
    public async Task UpdatePersonAsync_WhenTagKindIsMovie_ReturnsFailure()
    {
        // Arrange: Kind = Movie のタグ ID を人物に付与しようとすると失敗すること（種別不一致は 400）
        _tagDb.Tags.Add(new Tag { Id = 3, Name = "Action", Kind = TagKind.Movie });
        await _tagDb.SaveChangesAsync();

        var dto = new PersonUpdateDto { Id = 1, Name = "Tom Hanks", TagIds = new List<long> { 3 } };

        // Act
        var result = await _service.UpdatePersonAsync(dto);

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().NotBeOfType<KeyNotFoundException>();
        _mockRepo.Verify(r => r.UpdatePersonAsync(It.IsAny<Person>()), Times.Never);
    }

    #endregion

    #region GetMoviesByPersonIdAsync - grouping tests

    [Fact]
    public async Task GetMoviesByPersonIdAsync_WhenPersonHasMultipleCrewRoles_ReturnsSingleEntryWithJoinedJobs()
    {
        // Arrange
        var personId = 1L;
        var movie = new Movie { Id = 10, Title = "Movie A", OriginalTitle = "Movie A", Images = new List<Image>() };
        var credits = new List<MovieCredit>
        {
            new() { MovieId = 10, Movie = movie, PersonId = personId, Role = CreditRole.Director, CharacterName = string.Empty },
            new() { MovieId = 10, Movie = movie, PersonId = personId, Role = CreditRole.Writer, CharacterName = string.Empty }
        };
        _mockRepo.Setup(r => r.GetMoviesByPersonIdAsync(personId)).ReturnsAsync(credits);

        // Act
        var result = await _service.GetMoviesByPersonIdAsync(personId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var dto = result.Value;
        dto.Crew.Should().HaveCount(1);
        dto.Crew[0].MovieId.Should().Be(10);
        dto.Crew[0].Job.Should().Be("Director / Writer");
        dto.Cast.Should().BeEmpty();
    }

    [Fact]
    public async Task GetMoviesByPersonIdAsync_WhenPersonHasDuplicateCrewRole_DeduplicatesRole()
    {
        // Arrange
        var personId = 1L;
        var movie = new Movie { Id = 10, Title = "Movie A", OriginalTitle = "Movie A", Images = new List<Image>() };
        var credits = new List<MovieCredit>
        {
            new() { MovieId = 10, Movie = movie, PersonId = personId, Role = CreditRole.Director, CharacterName = string.Empty },
            new() { MovieId = 10, Movie = movie, PersonId = personId, Role = CreditRole.Director, CharacterName = string.Empty }
        };
        _mockRepo.Setup(r => r.GetMoviesByPersonIdAsync(personId)).ReturnsAsync(credits);

        // Act
        var result = await _service.GetMoviesByPersonIdAsync(personId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var dto = result.Value;
        dto.Crew.Should().HaveCount(1);
        dto.Crew[0].Job.Should().Be("Director");
    }

    [Fact]
    public async Task GetMoviesByPersonIdAsync_WhenPersonHasMultipleCastCreditsForSameMovie_ReturnsSingleEntryWithJoinedCharacterNames()
    {
        // Arrange
        var personId = 1L;
        var movie = new Movie { Id = 10, Title = "Movie A", OriginalTitle = "Movie A", Images = new List<Image>() };
        var credits = new List<MovieCredit>
        {
            new() { MovieId = 10, Movie = movie, PersonId = personId, Role = CreditRole.Cast, CharacterName = "Hero" },
            new() { MovieId = 10, Movie = movie, PersonId = personId, Role = CreditRole.Cast, CharacterName = "Villain" }
        };
        _mockRepo.Setup(r => r.GetMoviesByPersonIdAsync(personId)).ReturnsAsync(credits);

        // Act
        var result = await _service.GetMoviesByPersonIdAsync(personId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var dto = result.Value;
        dto.Cast.Should().HaveCount(1);
        dto.Cast[0].MovieId.Should().Be(10);
        dto.Cast[0].CharacterName.Should().Be("Hero / Villain");
        dto.Crew.Should().BeEmpty();
    }

    [Fact]
    public async Task GetMoviesByPersonIdAsync_WhenPersonHasDuplicateCastCharacterName_DeduplicatesCharacterName()
    {
        // Arrange
        var personId = 1L;
        var movie = new Movie { Id = 10, Title = "Movie A", OriginalTitle = "Movie A", Images = new List<Image>() };
        var credits = new List<MovieCredit>
        {
            new() { MovieId = 10, Movie = movie, PersonId = personId, Role = CreditRole.Cast, CharacterName = "Hero" },
            new() { MovieId = 10, Movie = movie, PersonId = personId, Role = CreditRole.Cast, CharacterName = "Hero" }
        };
        _mockRepo.Setup(r => r.GetMoviesByPersonIdAsync(personId)).ReturnsAsync(credits);

        // Act
        var result = await _service.GetMoviesByPersonIdAsync(personId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var dto = result.Value;
        dto.Cast.Should().HaveCount(1);
        dto.Cast[0].CharacterName.Should().Be("Hero");
    }

    [Fact]
    public async Task GetMoviesByPersonIdAsync_WhenPersonHasRolesInDifferentMovies_ReturnsOneEntryPerMovie()
    {
        // Arrange
        var personId = 1L;
        var movieA = new Movie { Id = 10, Title = "Movie A", OriginalTitle = "Movie A", Images = new List<Image>() };
        var movieB = new Movie { Id = 20, Title = "Movie B", OriginalTitle = "Movie B", Images = new List<Image>() };
        var credits = new List<MovieCredit>
        {
            new() { MovieId = 10, Movie = movieA, PersonId = personId, Role = CreditRole.Director, CharacterName = string.Empty },
            new() { MovieId = 20, Movie = movieB, PersonId = personId, Role = CreditRole.Writer, CharacterName = string.Empty }
        };
        _mockRepo.Setup(r => r.GetMoviesByPersonIdAsync(personId)).ReturnsAsync(credits);

        // Act
        var result = await _service.GetMoviesByPersonIdAsync(personId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var dto = result.Value;
        dto.Crew.Should().HaveCount(2);
        dto.Crew.Should().ContainSingle(c => c.MovieId == 10 && c.Job == "Director");
        dto.Crew.Should().ContainSingle(c => c.MovieId == 20 && c.Job == "Writer");
    }

    [Fact]
    public async Task GetMoviesByPersonIdAsync_WhenUserIdProvided_PopulatesOwnedAndReviewScore()
    {
        // Arrange
        var personId = 1L;
        var userId = Guid.NewGuid();
        var castMovie = new Movie { Id = 10, Title = "Cast Movie", OriginalTitle = "Cast Movie", Images = new List<Image>() };
        var crewMovie = new Movie { Id = 20, Title = "Crew Movie", OriginalTitle = "Crew Movie", Images = new List<Image>() };
        var credits = new List<MovieCredit>
        {
            new() { MovieId = 10, Movie = castMovie, PersonId = personId, Role = CreditRole.Cast, CharacterName = "Hero" },
            new() { MovieId = 20, Movie = crewMovie, PersonId = personId, Role = CreditRole.Director, CharacterName = string.Empty }
        };
        _mockRepo.Setup(r => r.GetMoviesByPersonIdAsync(personId)).ReturnsAsync(credits);

        var mockOwnership = new Mock<IUserMovieOwnershipRepository>();
        mockOwnership.Setup(r => r.GetOwnedMovieIdsAsync(userId, It.IsAny<IEnumerable<long>>()))
            .ReturnsAsync(new HashSet<long> { 10 });
        var mockReview = new Mock<IUserMovieReviewRepository>();
        mockReview.Setup(r => r.GetByMovieIdsAsync(userId, It.IsAny<IEnumerable<long>>()))
            .ReturnsAsync(new Dictionary<long, int> { { 20, 8 } });

        var service = new PersonsService(_mockLogger.Object, _mockRepo.Object, new PersonMapper(), _mockCache.Object, _tagRepository, ownershipRepository: mockOwnership.Object, reviewRepository: mockReview.Object);

        // Act
        var result = await service.GetMoviesByPersonIdAsync(personId, userId);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        var cast = result.Value.Cast.Single(c => c.MovieId == 10);
        cast.Owned.Should().BeTrue();
        cast.ReviewScore.Should().BeNull();
        var crew = result.Value.Crew.Single(c => c.MovieId == 20);
        crew.Owned.Should().BeFalse();
        crew.ReviewScore.Should().Be(8);
    }

    [Fact]
    public async Task GetMoviesByPersonIdAsync_WhenUserIdIsNull_DoesNotQueryUserContext()
    {
        // Arrange
        var personId = 1L;
        var movie = new Movie { Id = 10, Title = "Movie", OriginalTitle = "Movie", Images = new List<Image>() };
        var credits = new List<MovieCredit>
        {
            new() { MovieId = 10, Movie = movie, PersonId = personId, Role = CreditRole.Cast, CharacterName = "Hero" }
        };
        _mockRepo.Setup(r => r.GetMoviesByPersonIdAsync(personId)).ReturnsAsync(credits);

        var mockOwnership = new Mock<IUserMovieOwnershipRepository>();
        var mockReview = new Mock<IUserMovieReviewRepository>();
        var service = new PersonsService(_mockLogger.Object, _mockRepo.Object, new PersonMapper(), _mockCache.Object, _tagRepository, ownershipRepository: mockOwnership.Object, reviewRepository: mockReview.Object);

        // Act
        var result = await service.GetMoviesByPersonIdAsync(personId, userId: null);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Cast.Single().Owned.Should().BeFalse();
        result.Value.Cast.Single().ReviewScore.Should().BeNull();
        mockOwnership.Verify(r => r.GetOwnedMovieIdsAsync(It.IsAny<Guid>(), It.IsAny<IEnumerable<long>>()), Times.Never);
        mockReview.Verify(r => r.GetByMovieIdsAsync(It.IsAny<Guid>(), It.IsAny<IEnumerable<long>>()), Times.Never);
    }

    #endregion

    #region AddPersonImageAsync tests

    [Fact]
    public async Task AddPersonImageAsync_WhenImageServiceIsNull_ReturnsFailure()
    {
        // Arrange: ImageService なしで構築したサービス
        var service = new PersonsService(_mockLogger.Object, _mockRepo.Object, new PersonMapper(), _mockCache.Object, _tagRepository, imageService: null);
        await using var stream = new MemoryStream(new byte[] { 1, 2, 3 });

        // Act
        var result = await service.AddPersonImageAsync(1L, stream, "test.jpg", "image/jpeg");

        // Assert
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeOfType<InvalidOperationException>();
    }

    [Fact]
    public async Task AddPersonImageAsync_WhenImageServiceFails_ReturnsFailure()
    {
        // Arrange: ImageService が失敗を返す場合
        var mockImageService = new Mock<IImageService>();
        mockImageService
            .Setup(s => s.SaveFromFileAsync(It.IsAny<long>(), It.IsAny<Microsoft.AspNetCore.Http.IFormFile>()))
            .ReturnsAsync(DotNext.Result.FromException<ImageDto>(new InvalidOperationException("ストレージ保存失敗")));

        var service = new PersonsService(_mockLogger.Object, _mockRepo.Object, new PersonMapper(), _mockCache.Object, _tagRepository, imageService: mockImageService.Object);
        await using var stream = new MemoryStream(new byte[] { 1, 2, 3 });

        // Act
        var result = await service.AddPersonImageAsync(1L, stream, "test.jpg", "image/jpeg");

        // Assert
        result.IsSuccessful.Should().BeFalse();
    }

    [Fact]
    public async Task AddPersonImageAsync_WhenPersonNotFound_ReturnsFailure()
    {
        // Arrange: ImageService が KeyNotFoundException を返す場合
        var mockImageService = new Mock<IImageService>();
        mockImageService
            .Setup(s => s.SaveFromFileAsync(It.IsAny<long>(), It.IsAny<Microsoft.AspNetCore.Http.IFormFile>()))
            .ReturnsAsync(DotNext.Result.FromException<ImageDto>(new KeyNotFoundException("Person not found")));

        var service = new PersonsService(_mockLogger.Object, _mockRepo.Object, new PersonMapper(), _mockCache.Object, _tagRepository, imageService: mockImageService.Object);
        await using var stream = new MemoryStream(new byte[] { 1, 2, 3 });

        // Act
        var result = await service.AddPersonImageAsync(999L, stream, "test.jpg", "image/jpeg");

        // Assert
        result.IsSuccessful.Should().BeFalse();
    }

    [Fact]
    public async Task AddPersonImageAsync_WhenSuccessful_ReturnsImageDtoAndInvalidatesCache()
    {
        // Arrange
        var storedUrl = "http://filestorage/api/v1/images/abc-123";
        var imageDto = new ImageDto { Id = 42, Path = storedUrl, Source = "LocalStorage" };
        var externalIds = new List<ExternalServiceId>
        {
            new() { Provider = ExternalProvider.Tmdb, ExternalId = "1001" },
            new() { Provider = ExternalProvider.Imdb, ExternalId = "nm1001" }
        };
        IEnumerable<ExternalServiceId>? invalidatedExternalIds = null;

        var mockImageService = new Mock<IImageService>();
        mockImageService
            .Setup(s => s.SaveFromFileAsync(1L, It.IsAny<Microsoft.AspNetCore.Http.IFormFile>()))
            .ReturnsAsync(DotNext.Result.FromValue(imageDto));

        _mockRepo
            .Setup(r => r.GetPersonByIdAsync(1L))
            .ReturnsAsync(new Person
            {
                Id = 1,
                Name = "Test Person",
                ExternalIds = externalIds,
                Images = new List<Image>()
            });
        _mockCache
            .Setup(c => c.InvalidateAsync(1L, It.IsAny<IEnumerable<ExternalServiceId>>()))
            .Callback<long, IEnumerable<ExternalServiceId>>((_, ids) => invalidatedExternalIds = ids.ToList())
            .Returns(Task.CompletedTask);

        var service = new PersonsService(_mockLogger.Object, _mockRepo.Object, new PersonMapper(), _mockCache.Object, _tagRepository, imageService: mockImageService.Object);
        await using var stream = new MemoryStream(new byte[] { 1, 2, 3 });

        // Act
        var result = await service.AddPersonImageAsync(1L, stream, "photo.jpg", "image/jpeg");

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Id.Should().Be(42);
        result.Value.Path.Should().Be(storedUrl);
        _mockCache.Verify(c => c.InvalidateAsync(1L, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
        invalidatedExternalIds.Should().NotBeNull();
        invalidatedExternalIds.Should().BeEquivalentTo(externalIds);
    }

    [Fact]
    public async Task AddPersonImageAsync_WhenCacheInvalidationFails_ReturnsSuccess()
    {
        // Arrange: キャッシュ無効化が失敗しても成功を返すことを確認する
        var storedUrl = "http://filestorage/api/v1/images/abc-123";
        var imageDto = new ImageDto { Id = 42, Path = storedUrl, Source = "LocalStorage" };

        var mockImageService = new Mock<IImageService>();
        mockImageService
            .Setup(s => s.SaveFromFileAsync(1L, It.IsAny<Microsoft.AspNetCore.Http.IFormFile>()))
            .ReturnsAsync(DotNext.Result.FromValue(imageDto));

        _mockRepo
            .Setup(r => r.GetPersonByIdAsync(1L))
            .ReturnsAsync(new Person
            {
                Id = 1,
                Name = "Test Person",
                ExternalIds = new List<ExternalServiceId>(),
                Images = new List<Image>()
            });
        _mockCache
            .Setup(c => c.InvalidateAsync(1L, It.IsAny<IEnumerable<ExternalServiceId>>()))
            .ThrowsAsync(new InvalidOperationException("cache unavailable"));

        var service = new PersonsService(_mockLogger.Object, _mockRepo.Object, new PersonMapper(), _mockCache.Object, _tagRepository, imageService: mockImageService.Object);
        await using var stream = new MemoryStream(new byte[] { 1, 2, 3 });

        // Act
        var result = await service.AddPersonImageAsync(1L, stream, "photo.jpg", "image/jpeg");

        // Assert
        result.IsSuccessful.Should().BeTrue();
        result.Value.Id.Should().Be(42);
        result.Value.Path.Should().Be(storedUrl);
    }

    #endregion

    #region GetPersonByIdAsync - キャッシュテスト

    [Fact]
    public async Task GetPersonByIdAsync_WhenCacheHit_ReturnsCachedDtoWithoutHittingRepository()
    {
        // Arrange: キャッシュにデータが存在する場合
        var cachedDto = new PersonDetailDto { Id = 1, Name = "キャッシュ人物" };
        _mockCache.Setup(c => c.GetByIdAsync(1L)).ReturnsAsync(cachedDto);

        // Act
        var result = await _service.GetPersonByIdAsync(1L);

        // Assert: キャッシュから取得されること、リポジトリは呼ばれないこと
        result.IsSuccessful.Should().BeTrue();
        result.Value.Name.Should().Be("キャッシュ人物");
        _mockRepo.Verify(r => r.GetPersonByIdAsync(It.IsAny<long>()), Times.Never);
    }

    [Fact]
    public async Task GetPersonByIdAsync_WhenCacheMiss_HitsRepositoryAndSavesToCache()
    {
        // Arrange: キャッシュにデータが存在しない場合
        var person = new Person
        {
            Id = 1,
            Name = "DB人物",
            Images = new List<Image>(),
            ExternalIds = new List<ExternalServiceId>()
        };
        _mockRepo.Setup(r => r.GetPersonByIdAsync(1L)).ReturnsAsync(person);

        // Act
        var result = await _service.GetPersonByIdAsync(1L);

        // Assert: リポジトリから取得され、キャッシュに保存されること
        result.IsSuccessful.Should().BeTrue();
        result.Value.Name.Should().Be("DB人物");
        _mockRepo.Verify(r => r.GetPersonByIdAsync(1L), Times.Once);
        _mockCache.Verify(c => c.SetByIdAsync(1L, It.IsAny<PersonDetailDto>()), Times.Once);
    }

    [Fact]
    public async Task UpdatePersonAsync_WhenSuccessful_InvalidatesCache()
    {
        // Arrange: 更新後にキャッシュが無効化されること
        var dto = new PersonUpdateDto { Id = 5, Name = "更新後の人物" };
        var updatedPerson = new Person
        {
            Id = 5,
            Name = "更新後の人物",
            Images = new List<Image>(),
            ExternalIds = new List<ExternalServiceId>()
        };
        _mockRepo.Setup(r => r.UpdatePersonAsync(It.IsAny<Person>())).ReturnsAsync(updatedPerson);

        // Act
        await _service.UpdatePersonAsync(dto);

        // Assert: キャッシュが削除されること
        _mockCache.Verify(c => c.InvalidateAsync(5L, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
    }

    [Fact]
    public async Task UpdatePersonAsync_WhenRemovingFileStorageImage_DeletesFromFileStorageBeforeUpdate()
    {
        // Arrange: LocalStorage 画像を削除対象にした場合、先に FileStorage 側削除が実行されること
        var imagePath = "https://storageaccount.blob.core.windows.net/images/abc123.jpg";
        var dto = new PersonUpdateDto
        {
            Id = 10,
            Name = "更新対象",
            ImageUrls = new List<ImageUpdateDTO>()
        };
        var existingPerson = new Person
        {
            Id = 10,
            Name = "更新対象",
            Images = new List<Image>
            {
                new() { Id = 100, Path = imagePath, Source = ImageSource.LocalStorage }
            },
            ExternalIds = new List<ExternalServiceId>()
        };
        var updatedPerson = new Person
        {
            Id = 10,
            Name = "更新対象",
            Images = new List<Image>(),
            ExternalIds = new List<ExternalServiceId>()
        };

        var mockFileStorage = new Mock<IFileStorageService>();
        mockFileStorage
            .Setup(f => f.DeleteImageAsync(imagePath, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _mockRepo.Setup(r => r.GetPersonByIdAsync(10)).ReturnsAsync(existingPerson);
        _mockRepo.Setup(r => r.UpdatePersonAsync(It.IsAny<Person>())).ReturnsAsync(updatedPerson);

        var service = new PersonsService(_mockLogger.Object, _mockRepo.Object, new PersonMapper(), _mockCache.Object, _tagRepository, mockFileStorage.Object);

        // Act
        var result = await service.UpdatePersonAsync(dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        mockFileStorage.Verify(f => f.DeleteImageAsync(imagePath, It.IsAny<CancellationToken>()), Times.Once);
        _mockRepo.Verify(r => r.UpdatePersonAsync(It.IsAny<Person>()), Times.Once);
    }

    [Fact]
    public async Task UpdatePersonAsync_WhenRemovingExternalImage_DoesNotCallFileStorageDelete()
    {
        // Arrange: External 画像の削除では FileStorage 削除 API を呼ばないこと
        var dto = new PersonUpdateDto
        {
            Id = 11,
            Name = "更新対象",
            ImageUrls = new List<ImageUpdateDTO>()
        };
        var existingPerson = new Person
        {
            Id = 11,
            Name = "更新対象",
            Images = new List<Image>
            {
                new() { Id = 200, Path = "https://example.com/images/sample.jpg", Source = ImageSource.External }
            },
            ExternalIds = new List<ExternalServiceId>()
        };
        var updatedPerson = new Person
        {
            Id = 11,
            Name = "更新対象",
            Images = new List<Image>(),
            ExternalIds = new List<ExternalServiceId>()
        };

        var mockFileStorage = new Mock<IFileStorageService>();
        _mockRepo.Setup(r => r.GetPersonByIdAsync(11)).ReturnsAsync(existingPerson);
        _mockRepo.Setup(r => r.UpdatePersonAsync(It.IsAny<Person>())).ReturnsAsync(updatedPerson);

        var service = new PersonsService(_mockLogger.Object, _mockRepo.Object, new PersonMapper(), _mockCache.Object, _tagRepository, mockFileStorage.Object);

        // Act
        var result = await service.UpdatePersonAsync(dto);

        // Assert
        result.IsSuccessful.Should().BeTrue();
        mockFileStorage.Verify(f => f.DeleteImageAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DeletePersonAsync_WhenSuccessful_InvalidatesCache()
    {
        // Arrange: 削除後にキャッシュが無効化されること
        _mockRepo.Setup(r => r.DeletePersonAsync(3L)).Returns(Task.CompletedTask);

        // Act
        await _service.DeletePersonAsync(3L);

        // Assert: キャッシュが削除されること
        _mockCache.Verify(c => c.InvalidateAsync(3L, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Once);
    }

    [Fact]
    public async Task GetPersonByExternalIdAsync_WhenCacheHit_ReturnsCachedDtoWithoutHittingRepository()
    {
        // Arrange: キャッシュにデータが存在する場合
        var cachedDto = new PersonDetailDto { Id = 99, Name = "外部キャッシュ人物" };
        _mockCache.Setup(c => c.GetByExternalIdAsync(ExternalProvider.Tmdb, "nm0000093")).ReturnsAsync(cachedDto);

        // Act
        var result = await _service.GetPersonByExternalIdAsync(ExternalProvider.Tmdb, "nm0000093");

        // Assert: キャッシュから取得されること、リポジトリは呼ばれないこと
        result.IsSuccessful.Should().BeTrue();
        result.Value.Name.Should().Be("外部キャッシュ人物");
        _mockRepo.Verify(r => r.GetPersonByExternalIdAsync(It.IsAny<ExternalProvider>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task GetPersonByExternalIdAsync_WhenCacheMiss_HitsRepositoryAndSavesToCache()
    {
        // Arrange: キャッシュにデータが存在しない場合
        var person = new Person
        {
            Id = 99,
            Name = "外部DB人物",
            Images = new List<Image>(),
            ExternalIds = new List<ExternalServiceId>()
        };
        _mockRepo.Setup(r => r.GetPersonByExternalIdAsync(ExternalProvider.Tmdb, "nm0000093")).ReturnsAsync(person);

        // Act
        var result = await _service.GetPersonByExternalIdAsync(ExternalProvider.Tmdb, "nm0000093");

        // Assert: リポジトリから取得され、キャッシュに保存されること
        result.IsSuccessful.Should().BeTrue();
        result.Value.Name.Should().Be("外部DB人物");
        _mockRepo.Verify(r => r.GetPersonByExternalIdAsync(ExternalProvider.Tmdb, "nm0000093"), Times.Once);
        _mockCache.Verify(c => c.SetByExternalIdAsync(ExternalProvider.Tmdb, "nm0000093", It.IsAny<PersonDetailDto>()), Times.Once);
    }

    #endregion
}
