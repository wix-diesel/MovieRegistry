using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegistry.Import.API.Infrastructures.Repository;

namespace MovieRegistry.Import.API.Application.Services;

internal static class ImportTaskEnqueue
{
    internal static async Task<ImportTask> SaveAsync(IImportTaskRepository repository, IMovieImportQueue queue,
        byte[] payload, ImportTaskRequester requester, CancellationToken ct, string? broadcastReceipt = null)
    {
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
        queue.Enqueue(task.TaskId);
        return task;
    }
}
