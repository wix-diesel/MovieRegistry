using MovieRegistry.Import.API.Domain.Entities;
using MovieCollector.Shared.Enums;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Import.API.Infrastructures.Repository;

/// <summary>
/// インポートタスクのリポジトリ インターフェース。
/// </summary>
public interface IImportTaskRepository
{
    /// <summary>
    /// 新しいインポートタスクを作成する。
    /// </summary>
    /// <param name="task">作成するタスク。</param>
    /// <param name="payloadJson">同時に保存する UTF-8 JSON 入力。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <returns>作成されたタスク。</returns>
    Task<ImportTask> CreateAsync(ImportTask task, byte[] payloadJson, CancellationToken cancellationToken);

    /// <summary>
    /// 指定された範囲のインポートタスクを取得する。
    /// </summary>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <param name="access">依頼者または管理者の参照範囲。</param>
    /// <returns>対象タスクの一覧（作成日時の昇順）。</returns>
    Task<IReadOnlyList<ImportTask>> GetAllAsync(ImportTaskAccess access, CancellationToken cancellationToken);

    /// <summary>
    /// タスク ID でインポートタスクを取得する。
    /// </summary>
    /// <param name="taskId">タスク ID。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <returns>タスクが見つかった場合はタスク、見つからない場合は null。</returns>
    Task<ImportTask?> GetAsync(Guid taskId, CancellationToken cancellationToken);

    /// <summary>指定された範囲に属するタスクを ID で取得する。</summary>
    Task<ImportTask?> GetAsync(Guid taskId, ImportTaskAccess access, CancellationToken cancellationToken);

    /// <summary>受付済みまたは指定時刻までに実行権が失効したタスクを、前のページの続きから最大100件取得します。</summary>
    Task<IReadOnlyList<ImportTaskRecoveryCandidate>> GetRecoveryCandidatesAsync(
        DateTime leaseCutoff, ImportTaskScanCursor? after, CancellationToken cancellationToken);

    /// <summary>
    /// インポートタスクを更新する。
    /// </summary>
    /// <param name="task">更新するタスク。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    Task UpdateAsync(ImportTask task, CancellationToken cancellationToken);

    /// <summary>
    /// ステータスが <see cref="ImportTaskStatus.Ready"/> のタスクを原子的に <see cref="ImportTaskStatus.Canceled"/> へ更新する。
    /// </summary>
    /// <param name="taskId">キャンセルするタスクの ID。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <param name="access">依頼者または管理者の参照範囲。</param>
    /// <returns>指定範囲の Ready タスクを更新できた場合は true。</returns>
    Task<bool> TryCancelAsync(Guid taskId, ImportTaskAccess access, CancellationToken cancellationToken);

    /// <summary>キャンセル済みタスクを再開させず、開始日時と処理中状態を原子的に記録します。</summary>
    Task<bool> TryStartAsync(Guid taskId, Guid leaseId, CancellationToken cancellationToken);

    /// <summary>同じ実行権を保持しているワーカーだけが期限を延長します。</summary>
    Task<bool> RenewLeaseAsync(Guid taskId, Guid leaseId, CancellationToken cancellationToken);

    /// <summary>実行可能なタスクの起動要求を予約する。</summary>
    Task<bool> TryReserveLaunchAsync(Guid taskId, Guid reservation, ImportTaskAccess? access, CancellationToken ct);

    /// <summary>同じ予約に対する起動失敗を記録する。</summary>
    Task RecordLaunchFailureAsync(Guid taskId, Guid reservation, string state, CancellationToken ct);

    /// <summary>実行権を解放して中断状態を記録する。</summary>
    Task ReleaseLeaseAsync(Guid taskId, Guid leaseId, DateTime? resumeAfter, bool failed, CancellationToken ct);

    /// <summary>入力件数と確定済みの結果を取得する。</summary>
    Task<IReadOnlyDictionary<int, ImportItemResultDto>> BeginItemsAsync(Guid taskId, Guid leaseId, int total, CancellationToken ct);

    /// <summary>単一の結果と進捗を同じトランザクションで保存する。</summary>
    Task SaveItemAsync(Guid taskId, Guid leaseId, int index, ImportItemResultDto result, CancellationToken ct);

    /// <summary>有効な実行権に紐づく SQL 保存済みの入力を読み取ります。</summary>
    Task<byte[]?> LoadPayloadAsync(Guid taskId, Guid leaseId, CancellationToken cancellationToken);

    /// <summary>有効な実行権で終了結果を保存し、保持指定のない SQL 入力を同時に削除します。</summary>
    Task<bool> CompleteProcessingAsync(ImportTask task, Guid leaseId, bool retainPayload, CancellationToken cancellationToken);

    /// <summary>キャンセル済みタスクの一致する保存先と更新日時だけを変更します。</summary>
    Task<bool> ClearCanceledPayloadAsync(Guid taskId, string expectedPath, CancellationToken cancellationToken);

    /// <summary>旧ファイル参照が残っているキャンセル済みタスクを、前のページの続きから最大100件取得します。</summary>
    Task<IReadOnlyList<ImportTask>> GetCanceledWithPayloadAsync(ImportTaskScanCursor? after, CancellationToken cancellationToken);
}

