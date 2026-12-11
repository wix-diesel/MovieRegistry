using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.Services;

namespace MovieRegistry.Import.API.Infrastructures;

internal sealed class LegacyImportPayloadMigration(
    IDbContextFactory<ImportTaskDbContext> contexts,
    IPayloadFileStorage files,
    ILogger<LegacyImportPayloadMigration> logger)
{
    /// <summary>未完了タスクの旧ファイルを、元のファイルを残したまま SQL に移行します。</summary>
    public async Task<bool> RunAsync(CancellationToken cancellationToken)
    {
        await using var context = await contexts.CreateDbContextAsync(cancellationToken);
        var pending = context.ImportTasks.Where(task => task.PayloadFilePath != string.Empty
            && (task.Status == ImportTaskStatus.Ready || task.Status == ImportTaskStatus.InProgress));
        var now = DateTime.UtcNow;
        if (await pending.AnyAsync(task => task.Status == ImportTaskStatus.InProgress
            && task.ProcessingLeaseExpiresAt > now, cancellationToken))
        {
            logger.LogError("実行権が有効な旧タスクがあります。全ワーカーを停止し、実行権の失効後に再実行してください。");
            return false;
        }

        var candidates = await pending.Select(task => new { task.TaskId, task.PayloadFilePath })
            .ToListAsync(cancellationToken);
        var migrated = 0;
        var counts = new int[4];
        foreach (var candidate in candidates)
        {
            try
            {
                var json = await files.LoadAsync(candidate.PayloadFilePath, cancellationToken);
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("タスクの入力 JSON がオブジェクトではありません。");

                var bytes = Encoding.UTF8.GetBytes(json);
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
                var affected = await pending.Where(task => task.TaskId == candidate.TaskId
                    && task.PayloadFilePath == candidate.PayloadFilePath
                    && (task.Status == ImportTaskStatus.Ready || task.ProcessingLeaseExpiresAt == null
                        || task.ProcessingLeaseExpiresAt <= now))
                    .ExecuteUpdateAsync(update => update.SetProperty(task => task.PayloadFilePath, string.Empty), cancellationToken);
                if (affected == 0)
                {
                    logger.LogWarning("旧タスク {TaskId} の状態またはファイル参照が変わりました。", candidate.TaskId);
                    continue;
                }

                context.ImportPayloads.Add(new ImportPayload { TaskId = candidate.TaskId, Json = bytes });
                await context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                migrated++;
                counts[bytes.Length switch
                {
                    <= 64 * 1024 => 0,
                    <= 1024 * 1024 => 1,
                    <= MovieImportApplicationService.MaxPayloadBytes => 2,
                    _ => 3
                }]++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError("旧タスク {TaskId} の入力を移行できませんでした。エラー種別: {ErrorType}",
                    candidate.TaskId, ex.GetType().Name);
            }
            finally
            {
                context.ChangeTracker.Clear();
            }
        }

        var remaining = await pending.CountAsync(cancellationToken);
        logger.LogInformation(
            "旧入力の移行件数 {Migrated}/{Candidates}、残り {Remaining} 件。サイズ別件数: 64 KiB 以下 {Small}、1 MiB 以下 {Medium}、32 MiB 以下 {Large}、32 MiB 超 {Oversize}。",
            migrated, candidates.Count, remaining, counts[0], counts[1], counts[2], counts[3]);
        return migrated == candidates.Count && remaining == 0;
    }
}
