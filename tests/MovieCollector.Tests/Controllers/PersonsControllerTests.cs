using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Controllers;
using DotNext;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using System.Security.Claims;

namespace MovieCollector.Tests.Controllers;

public class PersonsControllerTests
{
    private static readonly Guid TestUserId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private readonly Mock<ILogger<PersonsController>> _mockLogger;
    private readonly Mock<IPersonsService> _mockPersonsService;
    private readonly PersonsController _controller;

    public PersonsControllerTests()
    {
        _mockLogger = new Mock<ILogger<PersonsController>>();
        _mockPersonsService = new Mock<IPersonsService>();
        _controller = CreateController();
    }

    #region SearchPersonsAsync - 一覧取得 Tests

    [Fact]
    public async Task SearchPersonsAsync_WithNoQuery_WhenSuccessful_ReturnsOkWithPersons()
    {
        // Arrange
        var expectedPersonsList = new PersonsListDto
        {
            Page = 1,
            TotalPage = 1,
            TotalResults = 2,
            Results = new List<PersonSummaryDto>
            {
                new() { Id = 1, Name = "John Doe" },
                new() { Id = 2, Name = "Jane Smith" }
            }
        };
        var result = new Result<PersonsListDto>(expectedPersonsList);
        _mockPersonsService
            .Setup(s => s.GetPersonsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchPersonsAsync(null);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedPersonsList);
    }

    [Fact]
    public async Task SearchPersonsAsync_WithNoQuery_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var exception = new Exception("Database error");
        var result = new Result<PersonsListDto>(exception);
        _mockPersonsService
            .Setup(s => s.GetPersonsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchPersonsAsync(null);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    [Fact]
    public async Task SearchPersonsAsync_WithNegativeSkip_ReturnsBadRequest()
    {
        // Act
        var actionResult = await _controller.SearchPersonsAsync(null, skip: -1);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be("Skip parameter must be non-negative.");
    }

    [Fact]
    public async Task SearchPersonsAsync_WithZeroTake_ReturnsBadRequest()
    {
        // Act
        var actionResult = await _controller.SearchPersonsAsync(null, take: 0);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be("Take parameter must be positive.");
    }

    [Fact]
    public async Task SearchPersonsAsync_WithNoQuery_WithValidSortBy_CallsServiceWithCorrectParameters()
    {
        // Arrange
        var result = new Result<PersonsListDto>(new PersonsListDto { Results = new List<PersonSummaryDto>() });
        _mockPersonsService
            .Setup(s => s.GetPersonsAsync(0, 50, "name", "asc", null))
            .ReturnsAsync(result);

        // Act
        await _controller.SearchPersonsAsync(null, sortBy: "name", sortOrder: "asc");

        // Assert
        _mockPersonsService.Verify(s => s.GetPersonsAsync(0, 50, "name", "asc", null), Times.Once);
    }

    [Fact]
    public async Task SearchPersonsAsync_WithNoQuery_WithInvalidSortBy_ReturnsBadRequest()
    {
        // Act
        var actionResult = await _controller.SearchPersonsAsync(null, sortBy: "invalidField");

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be("Invalid sortBy value. Allowed values are 'name', 'createdAt', or 'reviewScore'.");
    }

    [Fact]
    public async Task SearchPersonsAsync_WithNoQuery_WithInvalidSortOrder_ReturnsBadRequest()
    {
        // Act
        var actionResult = await _controller.SearchPersonsAsync(null, sortOrder: "invalid");

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be("Invalid sortOrder value. Allowed values are 'asc' and 'desc'.");
    }

    #endregion

    #region SearchPersonsAsync - reviewScore ソート Tests

    /// <summary>
    /// テスト用のコントローラを生成し、指定した oid クレームを設定します。
    /// </summary>
    private PersonsController CreateController(string? oid = "00000000-0000-0000-0000-000000000001")
    {
        var claims = new List<Claim>();
        if (oid != null)
        {
            claims.Add(new Claim("app_user_id", oid));
        }

        var identity = new ClaimsIdentity(claims, Microsoft.Extensions.Hosting.FirebaseHumanDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        var controller = new PersonsController(
            TestUserContext.Firebase,
            _mockLogger.Object,
            _mockPersonsService.Object);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };

        return controller;
    }

    [Fact]
    public async Task SearchPersonsAsync_WithNoQuery_WithReviewScoreSort_ResolvesUserAndCallsServiceWithUserId()
    {
        // Arrange
        var result = new Result<PersonsListDto>(new PersonsListDto { Results = new List<PersonSummaryDto>() });
        _mockPersonsService
            .Setup(s => s.GetPersonsAsync(0, 50, "reviewScore", "desc", TestUserId))
            .ReturnsAsync(result);

        var controller = CreateController();

        // Act
        var actionResult = await controller.SearchPersonsAsync(null, sortBy: "reviewScore", sortOrder: "desc");

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockPersonsService.Verify(s => s.GetPersonsAsync(0, 50, "reviewScore", "desc", TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchPersonsAsync_WithQuery_WithReviewScoreSort_ResolvesUserAndCallsSearchServiceWithUserId()
    {
        // Arrange
        var result = new Result<PersonsListDto>(new PersonsListDto { Results = new List<PersonSummaryDto>() });
        _mockPersonsService
            .Setup(s => s.SearchPersonsByNameAsync("John", 0, 50, "reviewScore", "asc", TestUserId))
            .ReturnsAsync(result);

        var controller = CreateController();

        // Act
        var actionResult = await controller.SearchPersonsAsync("John", sortBy: "reviewScore", sortOrder: "asc");

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockPersonsService.Verify(s => s.SearchPersonsByNameAsync("John", 0, 50, "reviewScore", "asc", TestUserId), Times.Once);
    }

    [Fact]
    public async Task SearchPersonsAsync_WithNoQuery_WithTagFilter_CallsServiceWithTagId()
    {
        // Arrange
        var tagId = 7L;
        var result = new Result<PersonsListDto>(new PersonsListDto { Results = new List<PersonSummaryDto>() });
        _mockPersonsService
            .Setup(s => s.GetPersonsAsync(0, 50, null, null, null, tagId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchPersonsAsync(null, tagId: tagId);

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockPersonsService.Verify(s => s.GetPersonsAsync(0, 50, null, null, null, tagId), Times.Once);
    }

    [Fact]
    public async Task SearchPersonsAsync_WithQuery_WithTagFilter_PassesTagIdToNameSearch()
    {
        // Arrange
        var tagId = 7L;
        var result = new Result<PersonsListDto>(new PersonsListDto { Results = new List<PersonSummaryDto>() });
        _mockPersonsService
            .Setup(s => s.SearchPersonsByNameAsync("John", 0, 50, null, null, null, tagId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchPersonsAsync("John", tagId: tagId);

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
        _mockPersonsService.Verify(s => s.SearchPersonsByNameAsync("John", 0, 50, null, null, null, tagId), Times.Once);
    }

    [Fact]
    public async Task SearchPersonsAsync_WithNonPositiveTagId_ReturnsBadRequest()
    {
        // Act
        var actionResult = await _controller.SearchPersonsAsync(null, tagId: 0);

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task SearchPersonsAsync_WithReviewScoreSort_WhenNoAppUserIdClaim_ReturnsUnauthorized()
    {
        // Arrange: app_user_id クレームなし
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.SearchPersonsAsync(null, sortBy: "reviewScore");

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task SearchPersonsAsync_WithQueryAndReviewScoreSort_WhenNoAppUserIdClaim_ReturnsUnauthorized()
    {
        // Arrange: app_user_id クレームなし（検索＋reviewScore）
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.SearchPersonsAsync("John", sortBy: "reviewScore");

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    #endregion

    #region GetPersonCountAsync Tests

    [Fact]
    public async Task GetPersonCountAsync_WhenSuccessful_ReturnsOkWithCount()
    {
        // Arrange
        var expectedCount = 1234;
        var result = new Result<int>(expectedCount);
        _mockPersonsService
            .Setup(s => s.GetPersonCountAsync())
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetPersonCountAsync();

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().Be(expectedCount);
    }

    [Fact]
    public async Task GetPersonCountAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var exception = new Exception("Database error");
        var result = new Result<int>(exception);
        _mockPersonsService
            .Setup(s => s.GetPersonCountAsync())
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetPersonCountAsync();

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region SearchPersonsAsync - 検索 Tests

    [Fact]
    public async Task SearchPersonsAsync_WhenSuccessful_ReturnsOkWithMatchingPersons()
    {
        // Arrange
        var query = "John";
        var expectedPersonsList = new PersonsListDto
        {
            Page = 1,
            TotalPage = 1,
            TotalResults = 2,
            Results = new List<PersonSummaryDto>
            {
                new() { Id = 1, Name = "John Doe" },
                new() { Id = 2, Name = "Johnny Depp" }
            }
        };
        var result = new Result<PersonsListDto>(expectedPersonsList);
        _mockPersonsService
            .Setup(s => s.SearchPersonsByNameAsync(query, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchPersonsAsync(query);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedPersonsList);
    }

    [Fact]
    public async Task SearchPersonsAsync_WhenQueryIsNull_CallsGetPersonsService()
    {
        // Arrange
        string? query = null;
        var result = new Result<PersonsListDto>(new PersonsListDto { Results = new List<PersonSummaryDto>() });
        _mockPersonsService
            .Setup(s => s.GetPersonsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchPersonsAsync(query!);

        // Assert
        _mockPersonsService.Verify(s => s.GetPersonsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()), Times.Once);
        actionResult.Result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task SearchPersonsAsync_WhenQueryIsEmpty_CallsGetPersonsService()
    {
        // Arrange
        var result = new Result<PersonsListDto>(new PersonsListDto { Results = new List<PersonSummaryDto>() });
        _mockPersonsService
            .Setup(s => s.GetPersonsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchPersonsAsync("");

        // Assert
        _mockPersonsService.Verify(s => s.GetPersonsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()), Times.Once);
        actionResult.Result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task SearchPersonsAsync_WhenQueryIsWhitespace_CallsGetPersonsService()
    {
        // Arrange
        var result = new Result<PersonsListDto>(new PersonsListDto { Results = new List<PersonSummaryDto>() });
        _mockPersonsService
            .Setup(s => s.GetPersonsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchPersonsAsync("   ");

        // Assert
        _mockPersonsService.Verify(s => s.GetPersonsAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()), Times.Once);
        actionResult.Result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public async Task SearchPersonsAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var query = "John";
        var exception = new Exception("Database error");
        var result = new Result<PersonsListDto>(exception);
        _mockPersonsService
            .Setup(s => s.SearchPersonsByNameAsync(query, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchPersonsAsync(query);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    [Fact]
    public async Task SearchPersonsAsync_WhenNoMatchesFound_ReturnsOkWithEmptyList()
    {
        // Arrange
        var query = "NonExistentPerson";
        var emptyPersonsList = new PersonsListDto
        {
            Page = 1,
            TotalPage = 1,
            TotalResults = 0,
            Results = new List<PersonSummaryDto>()
        };
        var result = new Result<PersonsListDto>(emptyPersonsList);
        _mockPersonsService
            .Setup(s => s.SearchPersonsByNameAsync(query, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<Guid?>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.SearchPersonsAsync(query);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(emptyPersonsList);
    }

    #endregion

    #region GetPersonAsync Tests

    [Fact]
    public async Task GetPersonAsync_WhenPersonExists_ReturnsOkWithPerson()
    {
        // Arrange
        var personId = 1L;
        var expectedPerson = new PersonDetailDto { Id = personId, Name = "John Doe" };
        var result = new Result<PersonDetailDto>(expectedPerson);
        _mockPersonsService
            .Setup(s => s.GetPersonByIdAsync(personId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetPersonAsync(personId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedPerson);
    }

    [Fact]
    public async Task GetPersonAsync_ResponseIncludesTags()
    {
        // Arrange: 詳細レスポンスに tags が含まれること
        var personId = 1L;
        var expectedPerson = new PersonDetailDto
        {
            Id = personId,
            Name = "John Doe",
            Tags = new List<TagDTO> { new() { Id = 5, Name = "Veteran", Kind = TagKind.Person } },
        };
        _mockPersonsService
            .Setup(s => s.GetPersonByIdAsync(personId))
            .ReturnsAsync(new Result<PersonDetailDto>(expectedPerson));

        // Act
        var actionResult = await _controller.GetPersonAsync(personId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var dto = okResult.Value.Should().BeOfType<PersonDetailDto>().Subject;
        dto.Tags.Should().ContainSingle(t => t.Name == "Veteran");
    }

    [Fact]
    public async Task GetPersonAsync_WhenPersonNotFound_ReturnsNotFound()
    {
        // Arrange
        var personId = 999L;
        var result = new Result<PersonDetailDto>(new KeyNotFoundException());
        _mockPersonsService
            .Setup(s => s.GetPersonByIdAsync(personId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetPersonAsync(personId);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {personId} is not found.");
    }

    [Fact]
    public async Task GetPersonAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var personId = 1L;
        var exception = new Exception("Database error");
        var result = new Result<PersonDetailDto>(exception);
        _mockPersonsService
            .Setup(s => s.GetPersonByIdAsync(personId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetPersonAsync(personId);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region CreatePersonAsync Tests

    [Fact]
    public async Task CreatePersonAsync_WhenSuccessful_ReturnsCreatedAtAction()
    {
        // Arrange
        var registerDto = new PersonRegisterDto { Name = "New Person" };
        var createdPerson = new PersonDetailDto { Id = 1, Name = "New Person" };
        var result = new Result<PersonDetailDto>(createdPerson);
        _mockPersonsService
            .Setup(s => s.AddPersonAsync(registerDto))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.CreatePersonAsync(registerDto);

        // Assert
        var createdResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        createdResult.Value.Should().BeEquivalentTo(createdPerson);
    }

    [Fact]
    public async Task CreatePersonAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var registerDto = new PersonRegisterDto { Name = "New Person" };
        var exception = new Exception("Validation error");
        var result = new Result<PersonDetailDto>(exception);
        _mockPersonsService
            .Setup(s => s.AddPersonAsync(registerDto))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.CreatePersonAsync(registerDto);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region CreatePersonsAsync Tests

    [Fact]
    public async Task CreatePersonsAsync_WhenSuccessful_ReturnsOkWithCreatedPersons()
    {
        // Arrange
        var dtos = new List<PersonRegisterDto>
        {
            new() { Name = "Person One" },
            new() { Name = "Person Two" }
        };
        var createdPersons = new List<PersonDetailDto>
        {
            new() { Id = 1, Name = "Person One" },
            new() { Id = 2, Name = "Person Two" }
        };
        var result = new Result<List<PersonDetailDto>>(createdPersons);
        _mockPersonsService
            .Setup(s => s.AddPersonsAsync(dtos))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.CreatePersonsAsync(dtos);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(createdPersons);
    }

    [Fact]
    public async Task CreatePersonsAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var dtos = new List<PersonRegisterDto> { new() { Name = "Person One" } };
        var exception = new Exception("Validation error");
        var result = new Result<List<PersonDetailDto>>(exception);
        _mockPersonsService
            .Setup(s => s.AddPersonsAsync(dtos))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.CreatePersonsAsync(dtos);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region UpdatePersonAsync Tests

    [Fact]
    public async Task UpdatePersonAsync_WhenSuccessful_ReturnsOkWithUpdatedPerson()
    {
        // Arrange
        var personId = 1L;
        var updateDto = new PersonUpdateDto { Id = personId, Name = "Updated Person" };
        var updatedPerson = new PersonDetailDto { Id = personId, Name = "Updated Person" };
        var result = new Result<PersonDetailDto>(updatedPerson);
        _mockPersonsService
            .Setup(s => s.UpdatePersonAsync(It.Is<PersonUpdateDto>(d => d.Id == personId)))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.UpdatePersonAsync(personId, updateDto);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(updatedPerson);
    }

    [Fact]
    public async Task UpdatePersonAsync_WhenPersonNotFound_ReturnsNotFound()
    {
        // Arrange
        var personId = 999L;
        var updateDto = new PersonUpdateDto { Id = personId, Name = "Updated Person" };
        var result = new Result<PersonDetailDto>(new KeyNotFoundException());
        _mockPersonsService
            .Setup(s => s.UpdatePersonAsync(It.IsAny<PersonUpdateDto>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.UpdatePersonAsync(personId, updateDto);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {personId} is not found.");
    }

    [Fact]
    public async Task UpdatePersonAsync_WhenDtoIsNull_ReturnsBadRequest()
    {
        // Arrange
        var personId = 1L;
        PersonUpdateDto? dto = null;

        // Act
        var actionResult = await _controller.UpdatePersonAsync(personId, dto!);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be("Request body is null.");
    }

    [Fact]
    public async Task UpdatePersonAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var personId = 1L;
        var updateDto = new PersonUpdateDto { Id = personId, Name = "Updated Person" };
        var exception = new Exception("Database error");
        var result = new Result<PersonDetailDto>(exception);
        _mockPersonsService
            .Setup(s => s.UpdatePersonAsync(It.IsAny<PersonUpdateDto>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.UpdatePersonAsync(personId, updateDto);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        var problemDetails = badRequestResult.Value.Should().BeOfType<ProblemDetails>().Subject;
        problemDetails.Title.Should().Be("人物の更新に失敗しました。");
        problemDetails.Detail.Should().Be(exception.Message);
        problemDetails.Status.Should().Be(StatusCodes.Status400BadRequest);
    }

    [Fact]
    public async Task UpdatePersonAsync_PassesTagIdsThroughToService()
    {
        // Arrange: DTO の TagIds がサービスへそのまま渡ること
        var personId = 1L;
        var updateDto = new PersonUpdateDto { Id = personId, Name = "Updated Person", TagIds = new List<long> { 1, 2 } };
        var updatedPerson = new PersonDetailDto { Id = personId, Name = "Updated Person" };
        _mockPersonsService
            .Setup(s => s.UpdatePersonAsync(It.Is<PersonUpdateDto>(d => d.TagIds != null && d.TagIds.SequenceEqual(new long[] { 1, 2 }))))
            .ReturnsAsync(new Result<PersonDetailDto>(updatedPerson));

        // Act
        var actionResult = await _controller.UpdatePersonAsync(personId, updateDto);

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
    }

    #endregion

    #region DeletePersonAsync Tests

    [Fact]
    public async Task DeletePersonAsync_WhenSuccessful_ReturnsNoContent()
    {
        // Arrange
        var personId = 1L;
        var result = new Result<bool>(true);
        _mockPersonsService
            .Setup(s => s.DeletePersonAsync(personId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.DeletePersonAsync(personId);

        // Assert
        actionResult.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task DeletePersonAsync_WhenPersonNotFound_ReturnsNotFound()
    {
        // Arrange
        var personId = 999L;
        var result = new Result<bool>(new KeyNotFoundException());
        _mockPersonsService
            .Setup(s => s.DeletePersonAsync(personId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.DeletePersonAsync(personId);

        // Assert
        var notFoundResult = actionResult.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {personId} is not found.");
    }

    [Fact]
    public async Task DeletePersonAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var personId = 1L;
        var exception = new Exception("Database error");
        var result = new Result<bool>(exception);
        _mockPersonsService
            .Setup(s => s.DeletePersonAsync(personId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.DeletePersonAsync(personId);

        // Assert
        var badRequestResult = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region GetPersonByExternalIdAsync Tests

    [Fact]
    public async Task GetPersonByExternalIdAsync_WhenSuccessful_ReturnsOkWithPerson()
    {
        // Arrange
        var provider = "tmdb";
        var externalId = "12345";
        var expectedPerson = new PersonDetailDto { Id = 1, Name = "John Doe" };
        var result = new Result<PersonDetailDto>(expectedPerson);
        _mockPersonsService
            .Setup(s => s.GetPersonByExternalIdAsync(ExternalProvider.Tmdb, externalId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetPersonByExternalIdAsync(provider, externalId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedPerson);
    }

    [Fact]
    public async Task GetPersonByExternalIdAsync_WhenPersonNotFound_ReturnsNotFound()
    {
        // Arrange
        var provider = "tmdb";
        var externalId = "99999";
        var exception = new KeyNotFoundException("Person not found");
        var result = new Result<PersonDetailDto>(exception);
        _mockPersonsService
            .Setup(s => s.GetPersonByExternalIdAsync(ExternalProvider.Tmdb, externalId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetPersonByExternalIdAsync(provider, externalId);

        // Assert
        actionResult.Result.Should().BeOfType<NotFoundObjectResult>();
    }

    [Fact]
    public async Task GetPersonByExternalIdAsync_WithInvalidProvider_ReturnsBadRequest()
    {
        // Arrange
        var provider = "invalid_provider";
        var externalId = "12345";

        // Act
        var actionResult = await _controller.GetPersonByExternalIdAsync(provider, externalId);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().NotBeNull();
        badRequestResult.Value.ToString().Should().Contain("Invalid provider");
    }

    [Fact]
    public async Task GetPersonByExternalIdAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var provider = "imdb";
        var externalId = "nm1234567";
        var exception = new Exception("Database error");
        var result = new Result<PersonDetailDto>(exception);
        _mockPersonsService
            .Setup(s => s.GetPersonByExternalIdAsync(ExternalProvider.Imdb, externalId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetPersonByExternalIdAsync(provider, externalId);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region GetMoviesByPersonIdAsync Tests

    [Fact]
    public async Task GetMoviesByPersonIdAsync_WhenSuccessful_ReturnsOkWithCredits()
    {
        // Arrange
        var personId = 1L;
        var expectedCredits = new PersonMovieCreditsDto
        {
            Cast = new List<PersonCastMovieCreditDto>
            {
                new() { MovieId = 10, MovieTitle = "Movie A", CharacterName = "Hero" }
            },
            Crew = new List<PersonCrewMovieCreditDto>
            {
                new() { MovieId = 20, MovieTitle = "Movie B", Job = "Director" }
            }
        };
        var result = new Result<PersonMovieCreditsDto>(expectedCredits);
        _mockPersonsService
            .Setup(s => s.GetMoviesByPersonIdAsync(personId, TestUserId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetMoviesByPersonIdAsync(personId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expectedCredits);
    }

    [Fact]
    public async Task GetMoviesByPersonIdAsync_WhenNoCreditsExist_ReturnsOkWithEmptyLists()
    {
        // Arrange
        var personId = 1L;
        var expectedCredits = new PersonMovieCreditsDto();
        var result = new Result<PersonMovieCreditsDto>(expectedCredits);
        _mockPersonsService
            .Setup(s => s.GetMoviesByPersonIdAsync(personId, TestUserId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetMoviesByPersonIdAsync(personId);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var credits = okResult.Value.Should().BeOfType<PersonMovieCreditsDto>().Subject;
        credits.Cast.Should().BeEmpty();
        credits.Crew.Should().BeEmpty();
    }

    [Fact]
    public async Task GetMoviesByPersonIdAsync_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var personId = 1L;
        var exception = new Exception("Database error");
        var result = new Result<PersonMovieCreditsDto>(exception);
        _mockPersonsService
            .Setup(s => s.GetMoviesByPersonIdAsync(personId, TestUserId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetMoviesByPersonIdAsync(personId);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    [Fact]
    public async Task GetMoviesByPersonIdAsync_WhenPersonDoesNotExist_ReturnsNotFound()
    {
        // Arrange
        var personId = 999L;
        var exception = new KeyNotFoundException("Person not found");
        var result = new Result<PersonMovieCreditsDto>(exception);
        _mockPersonsService
            .Setup(s => s.GetMoviesByPersonIdAsync(personId, TestUserId))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.GetMoviesByPersonIdAsync(personId);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {personId} is not found.");
    }
    #endregion
}
