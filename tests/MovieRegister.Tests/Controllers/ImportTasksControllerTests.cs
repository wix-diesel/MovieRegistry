using MovieRegister.Tests.Services;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;
using Microsoft.Extensions.Logging;
using Moq;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.Mappers;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Controllers;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures.Repository;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MovieRegister.Tests.Controllers;

/// <summary>
/// <see cref="ImportTasksController"/> のユニットテスト。
/// </summary>
public class ImportTasksControllerTests
{
    private readonly Mock<IImportTaskRepository> _mockTaskRepository;
    private readonly Mock<IMovieImportQueue> _mockQueue;
    private readonly Mock<ILogger<ImportTasksController>> _mockLogger;
    private readonly ImportTaskMapper _mapper;

    public ImportTasksControllerTests()
    {
        _mockTaskRepository = new Mock<IImportTaskRepository>();
        _mockTaskRepository.Setup(r => r.ClearCanceledPayloadAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _mockQueue = new Mock<IMovieImportQueue>();
        _mockLogger = new Mock<ILogger<ImportTasksController>>();
        // Mapperly は部分クラスのためコンパイル時にコード生成される実装を使用する
        _mapper = new ImportTaskMapper();
    }

    private ImportTasksController CreateController()
    {
        return new ImportTasksController(
            _mockTaskRepository.Object,
            ImportExecutionFixture.CreateDispatch(_mockTaskRepository.Object, _mockQueue.Object),
            _mapper,
            _mockLogger.Object,
            new ImportPayloadCleanupService(_mockTaskRepository.Object, CreateStorage(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<ImportPayloadCleanupService>.Instance), _mockQueue.Object)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(
                        [new("claims_version", "1"), new("app_user_id", Guid.NewGuid().ToString())], Microsoft.Extensions.Hosting.FirebaseHumanDefaults.AuthenticationScheme))
                }
            }
        };
    }

    private static IPayloadFileStorage CreateStorage()
    {
        var storage = new Mock<IPayloadFileStorage>();
        storage.Setup(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return storage.Object;
    }

    #region GetAllTasksAsync

    /// <summary>
    /// タスクが存在する場合、200 OK とタスク一覧が返ること。
    /// </summary>
    [Fact]
    public async Task GetAllTasksAsync_WithTasks_Returns200WithList()
    {
        // Arrange
        var tasks = new List<ImportTask>
        {
            new()
            {
                TaskId = Guid.NewGuid(),
                Status = ImportTaskStatus.Ready,
                PayloadFilePath = "/tmp/task.json",
                CreatedAt = DateTime.UtcNow.AddMinutes(-10),
                UpdatedAt = DateTime.UtcNow.AddMinutes(-10),
            },
            new()
            {
                TaskId = Guid.NewGuid(),
                Status = ImportTaskStatus.Completed,
                SuccessCount = 5,
                FailureCount = 1,
                PayloadFilePath = "/tmp/task.json",
                CreatedAt = DateTime.UtcNow.AddMinutes(-5),
                UpdatedAt = DateTime.UtcNow,
            },
        };

        _mockTaskRepository
            .Setup(r => r.GetAllAsync(It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(tasks);

        var controller = CreateController();

        // Act
        var result = await controller.GetAllTasksAsync(CancellationToken.None);

        // Assert
        var okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        var responses = okResult.Value.Should().BeAssignableTo<IEnumerable<ImportTaskStatusResponseDto>>().Subject.ToList();
        responses.Should().HaveCount(2);
        responses[0].Status.Should().Be(ImportTaskStatus.Ready);
        responses[0].SuccessCount.Should().BeNull();
        responses[1].Status.Should().Be(ImportTaskStatus.Completed);
        responses[1].SuccessCount.Should().Be(5);
        responses[1].FailureCount.Should().Be(1);
        // 一覧では Results を返さない
        responses[1].Results.Should().BeNull();
    }

    /// <summary>
    /// タスクが存在しない場合、200 OK と空リストが返ること。
    /// </summary>
    [Fact]
    public async Task GetAllTasksAsync_WithNoTasks_Returns200WithEmptyList()
    {
        // Arrange
        _mockTaskRepository
            .Setup(r => r.GetAllAsync(It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<ImportTask>());

        var controller = CreateController();

        // Act
        var result = await controller.GetAllTasksAsync(CancellationToken.None);

        // Assert
        var okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        var responses = okResult.Value.Should().BeAssignableTo<IEnumerable<ImportTaskStatusResponseDto>>().Subject.ToList();
        responses.Should().BeEmpty();
    }

    #endregion

    #region GetTaskStatusAsync

    /// <summary>
    /// 存在するタスク ID が指定された場合、200 OK とタスク情報が返ること。
    /// </summary>
    [Fact]
    public async Task GetTaskStatusAsync_WithExistingTaskId_Returns200()
    {
        // Arrange
        var taskId = Guid.NewGuid();
        var task = new ImportTask
        {
            TaskId = taskId,
            Status = ImportTaskStatus.Completed,
            SuccessCount = 10,
            FailureCount = 2,
            PayloadFilePath = "/tmp/task.json",
            CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            UpdatedAt = DateTime.UtcNow,
        };

        _mockTaskRepository
            .Setup(r => r.GetAsync(taskId, It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(task);

        var controller = CreateController();

        // Act
        var result = await controller.GetTaskStatusAsync(taskId, CancellationToken.None);

        // Assert
        var okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        var response = okResult.Value.Should().BeOfType<ImportTaskStatusResponseDto>().Subject;
        response.TaskId.Should().Be(taskId);
        response.Status.Should().Be(ImportTaskStatus.Completed);
        response.SuccessCount.Should().Be(10);
        response.FailureCount.Should().Be(2);
    }

    /// <summary>
    /// Completed で Results が設定されている場合、デシリアライズされた Results リストが返ること。
    /// </summary>
    [Fact]
    public async Task GetTaskStatusAsync_CompletedWithResults_ReturnsDeserializedResults()
    {
        // Arrange
        var taskId = Guid.NewGuid();
        var itemResults = new List<ImportItemResultDto>
        {
            new() { LineNumber = 2, Title = "Fight Club", Status = RegisterStatus.Success },
            new() { LineNumber = 3, Status = RegisterStatus.Failure, ErrorMessage = "作品の登録中にエラーが発生しました。詳細については管理者にお問い合わせください。" },
        };
        // バックグラウンドサービスは JsonStringEnumConverter でenum値を文字列として保存するため、
        // テストデータも同じ形式で作成する。
        var serializeOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() }
        };
        var task = new ImportTask
        {
            TaskId = taskId,
            Status = ImportTaskStatus.Completed,
            SuccessCount = 1,
            FailureCount = 1,
            Results = JsonSerializer.Serialize(itemResults, serializeOptions),
            PayloadFilePath = "/tmp/task.json",
            CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            UpdatedAt = DateTime.UtcNow,
        };

        _mockTaskRepository
            .Setup(r => r.GetAsync(taskId, It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(task);

        var controller = CreateController();

        // Act
        var result = await controller.GetTaskStatusAsync(taskId, CancellationToken.None);

        // Assert
        var okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        var response = okResult.Value.Should().BeOfType<ImportTaskStatusResponseDto>().Subject;
        response.Results.Should().HaveCount(2);
        response.Results![0].LineNumber.Should().Be(2);
        response.Results[0].Title.Should().Be("Fight Club");
        response.Results[0].Status.Should().Be(RegisterStatus.Success);
        response.Results[1].LineNumber.Should().Be(3);
        response.Results[1].Title.Should().BeNull();
        response.Results[1].Status.Should().Be(RegisterStatus.Failure);
        response.Results[1].ErrorMessage.Should().Be("作品の登録中にエラーが発生しました。詳細については管理者にお問い合わせください。");
    }

    /// <summary>
    /// Completed 以外のステータスの場合、SuccessCount・FailureCount・Results が null であること。
    /// </summary>
    [Theory]
    [InlineData(ImportTaskStatus.Ready)]
    [InlineData(ImportTaskStatus.InProgress)]
    [InlineData(ImportTaskStatus.Error)]
    [InlineData(ImportTaskStatus.Unknown)]
    [InlineData(ImportTaskStatus.Canceled)]
    public async Task GetTaskStatusAsync_WithNonCompletedStatus_ReturnsNullCounts(ImportTaskStatus status)
    {
        // Arrange
        var taskId = Guid.NewGuid();
        var task = new ImportTask
        {
            TaskId = taskId,
            Status = status,
            SuccessCount = 5,
            FailureCount = 1,
            PayloadFilePath = "/tmp/task.json",
            CreatedAt = DateTime.UtcNow.AddMinutes(-2),
            UpdatedAt = DateTime.UtcNow,
        };

        _mockTaskRepository
            .Setup(r => r.GetAsync(taskId, It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(task);

        var controller = CreateController();

        // Act
        var result = await controller.GetTaskStatusAsync(taskId, CancellationToken.None);

        // Assert
        var okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        var response = okResult.Value.Should().BeOfType<ImportTaskStatusResponseDto>().Subject;
        response.SuccessCount.Should().BeNull();
        response.FailureCount.Should().BeNull();
        response.Results.Should().BeNull();
    }

    /// <summary>
    /// 存在しないタスク ID が指定された場合、404 NotFound が返ること。
    /// </summary>
    [Fact]
    public async Task GetTaskStatusAsync_WithNonExistentTaskId_Returns404()
    {
        // Arrange
        var taskId = Guid.NewGuid();

        _mockTaskRepository
            .Setup(r => r.GetAsync(taskId, It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ImportTask?)null);

        var controller = CreateController();

        // Act
        var result = await controller.GetTaskStatusAsync(taskId, CancellationToken.None);

        // Assert
        result.Should().BeOfType<NotFoundResult>();
    }

    /// <summary>
    /// Completed ステータスで Results の JSON が不正な場合、500 にならず Results が null で返ること。
    /// </summary>
    [Fact]
    public async Task GetTaskStatusAsync_CompletedWithInvalidResultsJson_ReturnsNullResults()
    {
        // Arrange
        var taskId = Guid.NewGuid();
        var task = new ImportTask
        {
            TaskId = taskId,
            Status = ImportTaskStatus.Completed,
            SuccessCount = 1,
            FailureCount = 0,
            Results = "不正なJSON{{{",
            PayloadFilePath = "/tmp/task.json",
            CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            UpdatedAt = DateTime.UtcNow,
        };

        _mockTaskRepository
            .Setup(r => r.GetAsync(taskId, It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(task);

        var controller = CreateController();

        // Act
        var result = await controller.GetTaskStatusAsync(taskId, CancellationToken.None);

        // Assert
        var okResult = result.Should().BeOfType<OkObjectResult>().Subject;
        var response = okResult.Value.Should().BeOfType<ImportTaskStatusResponseDto>().Subject;
        response.Status.Should().Be(ImportTaskStatus.Completed);
        response.Results.Should().BeNull();
    }

    #endregion

    #region CancelTaskAsync

    /// <summary>
    /// Ready 状態のタスクをキャンセルすると 204 NoContent が返り、キューから削除・ステータスが Canceled に更新されること。
    /// </summary>
    [Fact]
    public async Task CancelTaskAsync_WithReadyTask_Returns204AndCancelsTask()
    {
        // Arrange
        var taskId = Guid.NewGuid();
        var task = new ImportTask
        {
            TaskId = taskId,
            Status = ImportTaskStatus.Ready,
            PayloadFilePath = "/tmp/task.json",
            CreatedAt = DateTime.UtcNow.AddMinutes(-1),
            UpdatedAt = DateTime.UtcNow.AddMinutes(-1),
        };

        _mockTaskRepository
            .Setup(r => r.GetAsync(taskId, It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(task);
        _mockTaskRepository
            .Setup(r => r.TryCancelAsync(taskId, It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var controller = CreateController();

        // Act
        var result = await controller.CancelTaskAsync(taskId, CancellationToken.None);

        // Assert
        result.Should().BeOfType<NoContentResult>();
        _mockQueue.Verify(q => q.TryRemove(taskId), Times.Once);
        _mockTaskRepository.Verify(r => r.TryCancelAsync(taskId, It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// 存在しないタスク ID が指定された場合、404 NotFound が返ること。
    /// </summary>
    [Fact]
    public async Task CancelTaskAsync_WithNonExistentTaskId_Returns404()
    {
        // Arrange
        var taskId = Guid.NewGuid();

        _mockTaskRepository
            .Setup(r => r.GetAsync(taskId, It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((ImportTask?)null);

        var controller = CreateController();

        // Act
        var result = await controller.CancelTaskAsync(taskId, CancellationToken.None);

        // Assert
        result.Should().BeOfType<NotFoundResult>();
        _mockQueue.Verify(q => q.TryRemove(It.IsAny<Guid>()), Times.Never);
        _mockTaskRepository.Verify(r => r.TryCancelAsync(It.IsAny<Guid>(), It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Ready 以外のステータスのタスクをキャンセルしようとすると 409 Conflict が返ること。
    /// </summary>
    [Theory]
    [InlineData(ImportTaskStatus.InProgress)]
    [InlineData(ImportTaskStatus.Completed)]
    [InlineData(ImportTaskStatus.Error)]
    [InlineData(ImportTaskStatus.Canceled)]
    [InlineData(ImportTaskStatus.Unknown)]
    public async Task CancelTaskAsync_WithNonReadyStatus_Returns409Conflict(ImportTaskStatus status)
    {
        // Arrange
        var taskId = Guid.NewGuid();
        var task = new ImportTask
        {
            TaskId = taskId,
            Status = status,
            PayloadFilePath = "/tmp/task.json",
            CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            UpdatedAt = DateTime.UtcNow,
        };

        _mockTaskRepository
            .Setup(r => r.GetAsync(taskId, It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(task);
        _mockTaskRepository
            .Setup(r => r.TryCancelAsync(taskId, It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var controller = CreateController();

        // Act
        var result = await controller.CancelTaskAsync(taskId, CancellationToken.None);

        // Assert
        result.Should().BeOfType<ConflictObjectResult>();
        _mockQueue.Verify(q => q.TryRemove(It.IsAny<Guid>()), Times.Never);
        _mockTaskRepository.Verify(r => r.TryCancelAsync(taskId, It.IsAny<ImportTaskAccess>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    #endregion
}

