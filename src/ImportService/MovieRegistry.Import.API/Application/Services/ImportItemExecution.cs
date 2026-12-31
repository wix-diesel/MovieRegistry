using System.Net;
using System.Net.Http.Json;
using MovieCollector.Shared.Authorization;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Infrastructures.Repository;

namespace MovieRegistry.Import.API.Application.Services;

/// <summary>実行中のタスクで作品ごとの登録結果と進捗を保存する。</summary>
public sealed class ImportItemExecution
{
    private readonly ImportExecutionContext _execution;
    private readonly IImportTaskRepository _repository;
    private readonly IHttpClientFactory _clients;
    private IReadOnlyDictionary<int, ImportItemResultDto>? _completed;
    private bool _reachedUnfinishedItem;

    internal ImportItemExecution(ImportExecutionContext execution, IImportTaskRepository repository, IHttpClientFactory clients)
    {
        _execution = execution;
        _repository = repository;
        _clients = clients;
    }

    internal async Task StartAsync(int total, CancellationToken ct)
    {
        if (_execution.Task is { } task)
            _completed = await _repository.BeginItemsAsync(task.TaskId, task.LeaseId, total, ct);
    }

    internal async Task<ImportItemResultDto> RunAsync(int index, Func<Task<ImportItemResultDto>> register,
        Func<ImportMovieReceipt, ImportItemResultDto> recover, CancellationToken ct)
    {
        if (_execution.Task is not { } task)
            return await register();

        if (_completed is not null && _completed.TryGetValue(index, out var previous))
            return previous;

        // 再開時に登録済みの可能性があるのは、最初の未確定行だけ。
        var checkReceipt = _execution.IsResuming && !_reachedUnfinishedItem;
        _reachedUnfinishedItem = true;
        _execution.ItemIndex = index;
        try
        {
            ImportItemResultDto result;
            for (var attempt = 0; ; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var receipt = checkReceipt || attempt > 0 ? await GetReceiptAsync(task, index, ct) : null;
                    result = receipt is null ? await register() : recover(receipt);
                    if (receipt is null && (checkReceipt || attempt > 0) &&
                        result.Status != RegisterStatus.Success &&
                        await GetReceiptAsync(task, index, ct) is { } committed)
                        result = recover(committed);
                    break;
                }
                catch (Exception ex) when (attempt < 2 && !ct.IsCancellationRequested && ImportRetryableException.IsTransient(ex))
                {
                    var delay = (ex as ImportRetryableException)?.RetryAfter ?? TimeSpan.FromSeconds(2 << attempt);
                    if (delay > TimeSpan.FromMinutes(1))
                        throw;
                    await Task.Delay(delay > TimeSpan.Zero ? delay : TimeSpan.FromSeconds(2 << attempt), ct);
                }
            }

            await _repository.SaveItemAsync(task.TaskId, task.LeaseId, index, result, ct);
            return result;
        }
        finally
        {
            _execution.ItemIndex = null;
        }
    }

    private async Task<ImportMovieReceipt?> GetReceiptAsync(ImportTaskContext task, int index, CancellationToken ct)
    {
        using var client = _clients.CreateClient("Catalog");
        var path = ImportItemContext.ReceiptPath + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Add(ImportTaskContext.HeaderName, task.ToString());
        using var response = await client.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NoContent)
            return null;

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ImportMovieReceipt>(ct) ?? throw new ImportRetryableException();
    }
}
