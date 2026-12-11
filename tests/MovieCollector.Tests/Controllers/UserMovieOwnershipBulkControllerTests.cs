using DotNext;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Moq;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Controllers;
using MovieCollector.Shared.DTOs;
using System.Security.Claims;

namespace MovieCollector.Tests.Controllers;

public class UserMovieOwnershipBulkControllerTests
{
    private static readonly Guid TestUserId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private readonly Mock<IUserMovieOwnershipService> _mockOwnershipService;
    private readonly Mock<ILogger<UserMovieOwnershipBulkController>> _mockLogger;

    public UserMovieOwnershipBulkControllerTests()
    {
        _mockOwnershipService = new Mock<IUserMovieOwnershipService>();
        _mockLogger = new Mock<ILogger<UserMovieOwnershipBulkController>>();
    }

    /// <summary>
    /// テスト用のコントローラを生成し、指定した oid クレームを設定します。
    /// </summary>
    private UserMovieOwnershipBulkController CreateController(string? oid = "00000000-0000-0000-0000-000000000001")
    {
        var claims = new List<Claim>();
        if (oid != null)
        {
            claims.Add(new Claim("app_user_id", oid));
        }

        var identity = new ClaimsIdentity(claims, Microsoft.Extensions.Hosting.FirebaseHumanDefaults.AuthenticationScheme);
        var principal = new ClaimsPrincipal(identity);

        var controller = new UserMovieOwnershipBulkController(
            TestUserContext.Firebase,
            _mockOwnershipService.Object,
            _mockLogger.Object);

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };

        return controller;
    }

    #region BulkUpsertByMovieIdAsync Tests

    [Fact]
    public async Task BulkUpsertByMovieIdAsync_WhenSuccessful_ReturnsOkWithResult()
    {
        // Arrange
        var items = new List<BulkMovieOwnershipItem>
        {
            new() { MovieId = 1L, Memo = "メモ1" },
            new() { MovieId = 2L },
        };
        var dto = new BulkUpsertMovieOwnershipByMovieIdDto { Items = items };
        var resultDto = new BulkUpsertMovieOwnershipResultDto
        {
            Succeeded = new List<UserMovieOwnershipDto>
            {
                new() { UserId = TestUserId, MovieId = 1L, Memo = "メモ1" },
                new() { UserId = TestUserId, MovieId = 2L },
            },
        };

        _mockOwnershipService
            .Setup(s => s.BulkUpsertAsync(TestUserId, It.IsAny<IEnumerable<BulkMovieOwnershipItem>>()))
            .ReturnsAsync(new Result<BulkUpsertMovieOwnershipResultDto>(resultDto));

        var controller = CreateController();

        // Act
        var actionResult = await controller.BulkUpsertByMovieIdAsync(dto);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(resultDto);
    }

    [Fact]
    public async Task BulkUpsertByMovieIdAsync_WhenItemsEmpty_ReturnsBadRequest()
    {
        // Arrange
        var dto = new BulkUpsertMovieOwnershipByMovieIdDto { Items = new List<BulkMovieOwnershipItem>() };
        var controller = CreateController();

        // Act
        var actionResult = await controller.BulkUpsertByMovieIdAsync(dto);

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task BulkUpsertByMovieIdAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var dto = new BulkUpsertMovieOwnershipByMovieIdDto { Items = new List<BulkMovieOwnershipItem> { new() { MovieId = 1L } } };
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.BulkUpsertByMovieIdAsync(dto);

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task BulkUpsertByMovieIdAsync_WhenOwnershipServiceFails_Returns500()
    {
        // Arrange
        var dto = new BulkUpsertMovieOwnershipByMovieIdDto { Items = new List<BulkMovieOwnershipItem> { new() { MovieId = 1L } } };

        _mockOwnershipService
            .Setup(s => s.BulkUpsertAsync(TestUserId, It.IsAny<IEnumerable<BulkMovieOwnershipItem>>()))
            .ReturnsAsync(new Result<BulkUpsertMovieOwnershipResultDto>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.BulkUpsertByMovieIdAsync(dto);

        // Assert
        var statusResult = actionResult.Result.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(500);
    }

    #endregion

    /// <summary>両 API が認証済みユーザーの ID でサービスを呼び出します。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Import_ログインユーザーの入力を処理する(bool add)
    {
        var dto = new OwnershipImportRequestDto { Items = [new() { InputIndex = 0, Source = "Imdb", Id = "tt0133093" }] };
        var rows = new List<OwnershipImportResultDto> { new() { InputIndex = 0, Status = add ? "Added" : "Ready" } };
        _mockOwnershipService.Setup(s => s.PreviewImportAsync(TestUserId, dto.Items)).ReturnsAsync(Result.FromValue(rows));
        _mockOwnershipService.Setup(s => s.AddImportAsync(TestUserId, dto.Items)).ReturnsAsync(Result.FromValue(rows));
        var controller = CreateController();
        var response = add ? await controller.AddImportAsync(dto) : await controller.PreviewImportAsync(dto);
        response.Result.Should().BeOfType<OkObjectResult>().Which.Value.Should().BeEquivalentTo(rows);
    }

    /// <summary>空入力・上限超過・入力番号の重複を両 API で拒否します。</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 501)]
    [InlineData(true, 501)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    public async Task Import_不正な入力一覧を拒否する(bool add, int count)
    {
        var dto = new OwnershipImportRequestDto { Items = Enumerable.Range(0, count)
            .Select(i => new OwnershipImportItemDto { InputIndex = count == 2 ? 0 : i, Source = "Registry", Id = "1" }).ToList() };
        var controller = CreateController();
        var response = add ? await controller.AddImportAsync(dto) : await controller.PreviewImportAsync(dto);
        response.Result.Should().BeOfType<BadRequestObjectResult>();
        _mockOwnershipService.VerifyNoOtherCalls();
    }

    /// <summary>ユーザー ID を解決できない要求は処理しません。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Import_認証情報なしでは登録できない(bool add)
    {
        var dto = new OwnershipImportRequestDto { Items = [new() { InputIndex = 0, Source = "Registry", Id = "1" }] };
        var controller = CreateController(oid: null);
        var response = add ? await controller.AddImportAsync(dto) : await controller.PreviewImportAsync(dto);
        response.Result.Should().BeOfType<UnauthorizedObjectResult>();
        _mockOwnershipService.VerifyNoOtherCalls();
    }

    /// <summary>サービス障害時に内部例外を公開せず、失敗を返します。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Import_障害時は500を返す(bool add)
    {
        var dto = new OwnershipImportRequestDto { Items = [new() { InputIndex = 0, Source = "Registry", Id = "1" }] };
        var failed = Result.FromException<List<OwnershipImportResultDto>>(new Exception("内部エラー"));
        _mockOwnershipService.Setup(s => s.PreviewImportAsync(TestUserId, dto.Items)).ReturnsAsync(failed);
        _mockOwnershipService.Setup(s => s.AddImportAsync(TestUserId, dto.Items)).ReturnsAsync(failed);
        var controller = CreateController();
        var response = add ? await controller.AddImportAsync(dto) : await controller.PreviewImportAsync(dto);
        response.Result.Should().BeOfType<ObjectResult>().Which.StatusCode.Should().Be(500);
    }

    #region BulkUpsertByTmdbIdAsync Tests

    [Fact]
    public async Task BulkUpsertByTmdbIdAsync_WhenSuccessful_ReturnsOkWithResult()
    {
        // Arrange
        var items = new List<BulkTmdbOwnershipItem>
        {
            new() { TmdbId = "550", Memo = "お気に入り" },
            new() { TmdbId = "999" },
        };
        var dto = new BulkUpsertMovieOwnershipByTmdbIdDto { Items = items };
        var resultDto = new BulkUpsertMovieOwnershipResultDto
        {
            Succeeded = new List<UserMovieOwnershipDto> { new() { UserId = TestUserId, MovieId = 1L, Memo = "お気に入り" } },
            NotFound = new List<string> { "999" },
        };

        _mockOwnershipService
            .Setup(s => s.BulkUpsertByTmdbIdAsync(TestUserId, It.IsAny<IEnumerable<BulkTmdbOwnershipItem>>()))
            .ReturnsAsync(new Result<BulkUpsertMovieOwnershipResultDto>(resultDto));

        var controller = CreateController();

        // Act
        var actionResult = await controller.BulkUpsertByTmdbIdAsync(dto);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(resultDto);
    }

    [Fact]
    public async Task BulkUpsertByTmdbIdAsync_WhenItemsEmpty_ReturnsBadRequest()
    {
        // Arrange
        var dto = new BulkUpsertMovieOwnershipByTmdbIdDto { Items = new List<BulkTmdbOwnershipItem>() };
        var controller = CreateController();

        // Act
        var actionResult = await controller.BulkUpsertByTmdbIdAsync(dto);

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task BulkUpsertByTmdbIdAsync_WhenNoOidClaim_ReturnsUnauthorized()
    {
        // Arrange
        var dto = new BulkUpsertMovieOwnershipByTmdbIdDto { Items = new List<BulkTmdbOwnershipItem> { new() { TmdbId = "550" } } };
        var controller = CreateController(oid: null);

        // Act
        var actionResult = await controller.BulkUpsertByTmdbIdAsync(dto);

        // Assert
        actionResult.Result.Should().BeOfType<UnauthorizedObjectResult>();
    }

    [Fact]
    public async Task BulkUpsertByTmdbIdAsync_WhenOwnershipServiceFails_Returns500()
    {
        // Arrange
        var dto = new BulkUpsertMovieOwnershipByTmdbIdDto { Items = new List<BulkTmdbOwnershipItem> { new() { TmdbId = "550" } } };

        _mockOwnershipService
            .Setup(s => s.BulkUpsertByTmdbIdAsync(TestUserId, It.IsAny<IEnumerable<BulkTmdbOwnershipItem>>()))
            .ReturnsAsync(new Result<BulkUpsertMovieOwnershipResultDto>(new Exception("DB error")));

        var controller = CreateController();

        // Act
        var actionResult = await controller.BulkUpsertByTmdbIdAsync(dto);

        // Assert
        var statusResult = actionResult.Result.Should().BeOfType<ObjectResult>().Subject;
        statusResult.StatusCode.Should().Be(500);
    }

    #endregion
}
