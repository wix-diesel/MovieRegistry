using Microsoft.EntityFrameworkCore;
using MovieRegistry.Import.API.Domain.Entities;
using MovieCollector.Shared.Enums;

namespace MovieRegistry.Import.API.Infrastructures.Repository;

/// <summary>
/// <see cref="IImportTaskRepository"/> の EF Core 実装。
/// </summary>
public class ImportTaskRepository : IImportTaskRepository
{
    private readonly IDbContextFactory<ImportTaskDbContext> _contextFactory;

    /// <summary>
    /// <see cref="ImportTaskRepository"/> の新しいインスタンスを生成する。
    /// </summary>
    public ImportTaskRepository(IDbContextFactory<ImportTaskDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    /// <inheritdoc />
    public async Task<ImportTask> CreateAsync(ImportTask task, byte[] payloadJson, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        context.ImportTasks.Add(task);
        context.ImportPayloads.Add(new ImportPayload { TaskId = task.TaskId, Json = payloadJson });
        await context.SaveChangesAsync(cancellationToken);
        return task;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ImportTask>> GetAllAsync(ImportTaskAccess access, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // 注意:
        // 一覧 API では大容量カラム（例: Results, Payload）は返却しない想定のため、
        // ここでは必要なプロパティのみをプロジェクションして取得する。
        // これにより、DB からの転送量およびメモリ使用量を削減する。
        return await InScope(context, access)
            .AsNoTracking()
            .OrderBy(t => t.CreatedAt)
            .Select(t => new ImportTask
            {
                // 一覧表示に必要なプロパティのみをコピーする。
                // 他に必須プロパティがある場合はここに追加すること。
                TaskId = t.TaskId,
                Status = t.Status,
                SuccessCount = t.SuccessCount,
                FailureCount = t.FailureCount,
                SkipCount = t.SkipCount,
                StartedAt = t.StartedAt,
                CompletedAt = t.CompletedAt,
                BroadcastReceipt = t.BroadcastReceipt,
                BroadcastMovieCount = t.BroadcastMovieCount,
                CreatedAt = t.CreatedAt,
                UpdatedAt = t.UpdatedAt,
                // Results や Payload などの大容量カラムは意図的にプロジェクションしない。
            })
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ImportTask?> GetAsync(Guid taskId, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        return await context.ImportTasks
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.TaskId == taskId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ImportTask?> GetAsync(Guid taskId, ImportTaskAccess access, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        return await InScope(context, access).AsNoTracking()
            .FirstOrDefaultAsync(t => t.TaskId == taskId, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ImportTaskRecoveryCandidate>> GetRecoveryCandidatesAsync(
        DateTime leaseCutoff, ImportTaskScanCursor? after, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var candidates = context.ImportTasks.AsNoTracking().Where(t => t.Status == ImportTaskStatus.Ready
            || (t.Status == ImportTaskStatus.InProgress && (t.ProcessingLeaseExpiresAt == null || t.ProcessingLeaseExpiresAt <= leaseCutoff)));
        return await ScanPage(candidates, after)
            .Select(t => new ImportTaskRecoveryCandidate(t.TaskId, t.Status, t.CreatedAt))
            .ToListAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task UpdateAsync(ImportTask task, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        context.ImportTasks.Update(task);
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> TryCancelAsync(Guid taskId, ImportTaskAccess access, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var now = DateTime.UtcNow;

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // 参照範囲と Ready 状態を更新条件に含め、所有者変更や処理開始との競合を防ぐ。
        var affected = await InScope(context, access)
            .Where(t => t.TaskId == taskId && t.Status == ImportTaskStatus.Ready)
            .ExecuteUpdateAsync(
                s => s
                    .SetProperty(t => t.Status, ImportTaskStatus.Canceled)
                    .SetProperty(t => t.UpdatedAt, now),
                cancellationToken);

        if (affected == 0)
            return false;

        await context.ImportPayloads.Where(p => p.TaskId == taskId).ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <inheritdoc />
    public async Task<bool> TryStartAsync(Guid taskId, Guid leaseId, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var now = DateTime.UtcNow;
        var affected = await context.ImportTasks
            .Where(t => t.TaskId == taskId && (t.Status == ImportTaskStatus.Ready || (t.Status == ImportTaskStatus.InProgress && (t.ProcessingLeaseExpiresAt == null || t.ProcessingLeaseExpiresAt <= now))))
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Status, ImportTaskStatus.InProgress)
                .SetProperty(t => t.StartedAt, t => t.StartedAt ?? now)
                .SetProperty(t => t.ProcessingLeaseId, leaseId)
                .SetProperty(t => t.ProcessingLeaseExpiresAt, now.AddMinutes(2))
                .SetProperty(t => t.UpdatedAt, now), cancellationToken);
        return affected > 0;
    }

    /// <inheritdoc />
    public async Task<bool> RenewLeaseAsync(Guid taskId, Guid leaseId, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var expires = DateTime.UtcNow.AddMinutes(2);
        return await WithActiveLease(context, taskId, leaseId)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ProcessingLeaseExpiresAt, expires), cancellationToken) > 0;
    }

    /// <inheritdoc />
    public async Task<byte[]?> LoadPayloadAsync(Guid taskId, Guid leaseId, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        return await WithActiveLease(context, taskId, leaseId)
            .Join(context.ImportPayloads, t => t.TaskId, p => p.TaskId, (_, p) => p.Json)
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <inheritdoc />
    public async Task<bool> CompleteProcessingAsync(ImportTask task, Guid leaseId, bool retainPayload, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var affected = await WithActiveLease(context, task.TaskId, leaseId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Status, task.Status)
                .SetProperty(t => t.CompletedAt, task.CompletedAt)
                .SetProperty(t => t.UpdatedAt, DateTime.UtcNow)
                .SetProperty(t => t.SuccessCount, task.SuccessCount)
                .SetProperty(t => t.FailureCount, task.FailureCount)
                .SetProperty(t => t.SkipCount, task.SkipCount)
                .SetProperty(t => t.Results, task.Results)
                .SetProperty(t => t.BroadcastMovieCount, task.BroadcastMovieCount)
                .SetProperty(t => t.ProcessingLeaseId, (Guid?)null)
                .SetProperty(t => t.ProcessingLeaseExpiresAt, (DateTime?)null), cancellationToken);
        if (affected == 0)
            return false;

        if (!retainPayload)
            await context.ImportPayloads.Where(p => p.TaskId == task.TaskId).ExecuteDeleteAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static IQueryable<ImportTask> WithActiveLease(ImportTaskDbContext context, Guid taskId, Guid leaseId)
    {
        var now = DateTime.UtcNow;
        return context.ImportTasks.Where(t => t.TaskId == taskId && t.Status == ImportTaskStatus.InProgress
            && t.ProcessingLeaseId == leaseId && t.ProcessingLeaseExpiresAt > now);
    }

    /// <inheritdoc />
    public async Task<bool> ClearCanceledPayloadAsync(Guid taskId, string expectedPath, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var now = DateTime.UtcNow;
        return await context.ImportTasks.Where(t => t.TaskId == taskId && t.Status == ImportTaskStatus.Canceled && t.PayloadFilePath == expectedPath)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.PayloadFilePath, string.Empty)
                .SetProperty(t => t.UpdatedAt, t => t.UpdatedAt > now ? t.UpdatedAt : now), cancellationToken) > 0;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<ImportTask>> GetCanceledWithPayloadAsync(ImportTaskScanCursor? after, CancellationToken cancellationToken)
    {
        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var candidates = context.ImportTasks.AsNoTracking()
            .Where(t => t.Status == ImportTaskStatus.Canceled && t.PayloadFilePath != string.Empty);
        return await ScanPage(candidates, after)
            .Select(t => new ImportTask
            {
                TaskId = t.TaskId,
                Status = t.Status,
                CreatedAt = t.CreatedAt,
                PayloadFilePath = t.PayloadFilePath
            })
            .ToListAsync(cancellationToken);
    }

    private static IQueryable<ImportTask> ScanPage(IQueryable<ImportTask> candidates, ImportTaskScanCursor? after)
    {
        if (after is { } cursor)
        {
            candidates = candidates.Where(t => t.CreatedAt > cursor.CreatedAt
                || (t.CreatedAt == cursor.CreatedAt && t.TaskId.CompareTo(cursor.TaskId) > 0));
        }

        return candidates.OrderBy(t => t.CreatedAt).ThenBy(t => t.TaskId).Take(ImportTaskScanCursor.PageSize);
    }

    private static IQueryable<ImportTask> InScope(ImportTaskDbContext context, ImportTaskAccess access)
    {
        if (access.UnresolvedOnly)
            return context.ImportTasks.Where(t => t.ActorKind == ImportTaskActorKind.Unknown);

        var humanTasks = context.ImportTasks.Where(t => t.ActorKind == ImportTaskActorKind.Human);
        return humanTasks.Where(t => t.RequestedByAppUserId == access.AppUserId);
    }
}
