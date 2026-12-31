using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures.Repository;

namespace MovieRegistry.Import.API.Application.Services;

internal static class ImportTaskEnqueue
{
    internal static async Task<ImportTask> SaveAsync(IImportTaskRepository repository, ImportJobDispatch? dispatch,
        byte[] payload, ImportTaskRequester requester, CancellationToken ct, string? broadcastReceipt = null)
    {
        if (dispatch is null)
            throw new InvalidOperationException("ジョブの受付を有効にしてください。");

        var now = DateTime.UtcNow;
        var task = new ImportTask
        {
            TaskId = Guid.NewGuid(),
            Status = ImportTaskStatus.Ready,
            CreatedAt = now,
            UpdatedAt = now,
            ActorKind = requester.Kind,
            RequestedByAppUserId = requester.AppUserId,
            RequestedByClientId = requester.ClientId,
            RequestedClaimsVersion = requester.ClaimsVersion,
            BroadcastReceipt = broadcastReceipt
        };
        await repository.CreateAsync(task, payload, ct);
        await dispatch.LaunchAcceptedAsync(task.TaskId);
        return task;
    }
}
