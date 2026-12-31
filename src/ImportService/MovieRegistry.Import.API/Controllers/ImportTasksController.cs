using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.Mappers;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures.Repository;

namespace MovieRegistry.Import.API.Controllers;

/// <summary>
/// インポートタスクの進捗を確認するコントローラー。
/// </summary>
[Route("api/v1/tasks")]
[ApiController]
public class ImportTasksController : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        // バックグラウンドサービスは JsonStringEnumConverter でenum値を文字列として保存するため、
        // デシリアライズ時も同じコンバーターを使用する必要がある。
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IImportTaskRepository _taskRepository;
    private readonly ImportJobDispatch _dispatch;
    private readonly IMovieImportQueue? _localQueue;
    private readonly ImportTaskMapper _mapper;
    private readonly ILogger<ImportTasksController> _logger;
    private readonly ImportPayloadCleanupService _payloadCleanup;

    /// <summary>
    /// <see cref="ImportTasksController"/> の新しいインスタンスを生成する。
    /// </summary>
    public ImportTasksController(
        IImportTaskRepository taskRepository,
        ImportJobDispatch dispatch,
        ImportTaskMapper mapper,
        ILogger<ImportTasksController> logger,
        ImportPayloadCleanupService payloadCleanup, IMovieImportQueue? localQueue = null)
    {
        _taskRepository = taskRepository;
        _dispatch = dispatch;
        _localQueue = localQueue;
        _mapper = mapper;
        _logger = logger;
        _payloadCleanup = payloadCleanup;
    }

    /// <summary>
    /// 依頼者本人のインポートタスクの一覧を取得する。
    /// </summary>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <returns>タスクの一覧。</returns>
    [HttpGet]
    [Authorize(FirebaseHumanDefaults.WriterCurrentPolicy)]
    [ProducesResponseType(typeof(IReadOnlyList<ImportTaskStatusResponseDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> GetAllTasksAsync(CancellationToken cancellationToken) =>
        RegisterAuthorization.GetRequester(User) is { } requester
            ? ListAsync(ImportTaskAccess.ForOwner(requester), cancellationToken)
            : Task.FromResult<IActionResult>(Forbid());

    /// <summary>所有者を確認できていない旧タスクの一覧を管理者に返す。</summary>
    [HttpGet("~/api/v1/admin/tasks")]
    [Authorize(FirebaseHumanDefaults.AdminCurrentPolicy)]
    [ProducesResponseType(typeof(IReadOnlyList<ImportTaskStatusResponseDto>), StatusCodes.Status200OK)]
    public Task<IActionResult> GetUnresolvedTasksAsync(CancellationToken cancellationToken) =>
        ListAsync(ImportTaskAccess.Unresolved, cancellationToken);

    private async Task<IActionResult> ListAsync(ImportTaskAccess access, CancellationToken cancellationToken)
    {
        var tasks = await _taskRepository.GetAllAsync(access, cancellationToken);
        var responses = tasks.Select(_mapper.ToResponse).ToList();
        return Ok(responses);
    }

    /// <summary>
    /// タスク ID でインポートタスクの進捗を取得する。
    /// </summary>
    /// <param name="taskId">タスク ID。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <returns>タスクの進捗情報。</returns>
    [HttpGet("{taskId:guid}", Name = "ImportTaskStatus")]
    [Authorize(FirebaseHumanDefaults.WriterCurrentPolicy)]
    [ProducesResponseType(typeof(ImportTaskStatusResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> GetTaskStatusAsync(Guid taskId, CancellationToken cancellationToken) =>
        RegisterAuthorization.GetRequester(User) is { } requester
            ? DetailAsync(taskId, ImportTaskAccess.ForOwner(requester), cancellationToken)
            : Task.FromResult<IActionResult>(Forbid());

    /// <summary>所有者を確認できていない旧タスクの進捗を管理者に返す。</summary>
    [HttpGet("~/api/v1/admin/tasks/{taskId:guid}")]
    [Authorize(FirebaseHumanDefaults.AdminCurrentPolicy)]
    [ProducesResponseType(typeof(ImportTaskStatusResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> GetUnresolvedTaskStatusAsync(Guid taskId, CancellationToken cancellationToken) =>
        DetailAsync(taskId, ImportTaskAccess.Unresolved, cancellationToken);

    private async Task<IActionResult> DetailAsync(Guid taskId, ImportTaskAccess access, CancellationToken cancellationToken)
    {
        var task = await _taskRepository.GetAsync(taskId, access, cancellationToken);
        if (task is null)
        {
            _logger.LogWarning("タスク {TaskId} が見つかりませんでした。", taskId);
            return NotFound();
        }

        IReadOnlyList<ImportItemResultDto>? results = null;
        BroadcastImportOutcome? broadcast = null;
        if (task.Status == ImportTaskStatus.Completed && !string.IsNullOrWhiteSpace(task.Results))
        {
            try
            {
                if (task.BroadcastReceipt is not null)
                {
                    broadcast = JsonSerializer.Deserialize<BroadcastImportOutcome>(task.Results, JsonOptions);
                    results = broadcast?.Movies;
                }
                else results = JsonSerializer.Deserialize<List<ImportItemResultDto>>(task.Results, JsonOptions);
            }
            catch (JsonException)
            {
                // 結果の JSON デシリアライズに失敗した場合は、ログに警告を出してフォールバックする
                _logger.LogWarning(
                    "タスク {TaskId} の結果 JSON のデシリアライズに失敗しました。",
                    taskId);
                results = null;
            }
        }

        var response = _mapper.ToDetailResponse(task, results);
        response.BroadcastRows = broadcast?.Rows;
        return Ok(response);
    }

    /// <summary>
    /// 指定されたインポートタスクをキャンセルする。
    /// Ready 状態のタスクのみキャンセル可能。
    /// </summary>
    /// <param name="taskId">キャンセルするタスクの ID。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <returns>キャンセル結果。</returns>
    [HttpDelete("{taskId:guid}")]
    [Authorize(FirebaseHumanDefaults.WriterCurrentPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> CancelTaskAsync(Guid taskId, CancellationToken cancellationToken) =>
        RegisterAuthorization.GetRequester(User) is { } requester
            ? CancelAsync(taskId, ImportTaskAccess.ForOwner(requester), cancellationToken)
            : Task.FromResult<IActionResult>(Forbid());

    /// <summary>依頼者本人の実行待ちまたは中断タスクを再起動する。</summary>
    [HttpPost("{taskId:guid}/retry")]
    [Authorize(FirebaseHumanDefaults.WriterCurrentPolicy)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> RetryAsync(Guid taskId, CancellationToken ct)
    {
        if (RegisterAuthorization.GetRequester(User) is not { } requester)
            return Forbid();

        var access = ImportTaskAccess.ForOwner(requester);
        if (await _taskRepository.GetAsync(taskId, access, ct) is null)
            return NotFound();

        DotNext.Result<bool> launch;
        try { launch = await _dispatch.LaunchAsync(taskId, access, ct); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ImportRetryableException.IsTransient(ex))
        {
            return Problem("起動要求を予約できませんでした。少し待ってから再実行してください。", statusCode: 503);
        }
        if (!launch.IsSuccessful)
            return Problem("ジョブの起動を確認できませんでした。少し待ってから再実行してください。", statusCode: 503);
        if (!launch.Value)
            return Conflict(new ProblemDetails { Detail = "現在はこのタスクを再実行できません。" });

        return AcceptedAtRoute("ImportTaskStatus", new { taskId }, new { taskId });
    }

    /// <summary>所有者を確認できていない Ready 状態の旧タスクを管理者が取り消す。</summary>
    [HttpDelete("~/api/v1/admin/tasks/{taskId:guid}")]
    [Authorize(FirebaseHumanDefaults.AdminCurrentPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public Task<IActionResult> CancelUnresolvedTaskAsync(Guid taskId, CancellationToken cancellationToken) =>
        CancelAsync(taskId, ImportTaskAccess.Unresolved, cancellationToken);

    private async Task<IActionResult> CancelAsync(Guid taskId, ImportTaskAccess access, CancellationToken cancellationToken)
    {
        var task = await _taskRepository.GetAsync(taskId, access, cancellationToken);
        if (task is null)
        {
            _logger.LogWarning("キャンセル対象のタスク {TaskId} が見つかりませんでした。", taskId);
            return NotFound();
        }

        // Ready 状態のタスクのみを原子的に Canceled へ更新する（TOCTOU 競合を回避）
        var canceled = await _taskRepository.TryCancelAsync(taskId, access, cancellationToken);
        if (!canceled)
        {
            _logger.LogWarning(
                "タスク {TaskId} はキャンセルできませんでした（取得時のステータス: {Status}）。既に処理中またはキャンセル済みの可能性があります。",
                taskId,
                task.Status);
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Detail = $"ステータスが '{task.Status}' のタスクはキャンセルできません。キャンセル可能なステータスは 'Ready' のみです。",
            });
        }

        _localQueue?.TryRemove(taskId);
        task.Status = ImportTaskStatus.Canceled;
        // 状態更新後はクライアント切断にかかわらず削除を試みる。失敗時は定期回収が再試行する。
        await _payloadCleanup.CleanupAsync(task, CancellationToken.None);

        _logger.LogInformation("タスク {TaskId} をキャンセルしました。", taskId);
        return NoContent();
    }
}
