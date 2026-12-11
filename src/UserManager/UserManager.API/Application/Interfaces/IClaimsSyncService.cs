using DotNext;

namespace UserManager.API.Application.Interfaces;

/// <summary>一人分の確定済み DB 状態を Firebase に同期する。</summary>
public interface IClaimsSyncService
{
    /// <summary>内部 ID の最新状態を同期する。強制再照合では次回試行時刻と同期済み状態を読み飛ばす。</summary>
    Task<Result<ClaimsSyncOutcome>> SyncAsync(Guid userId, bool force = false, CancellationToken ct = default);
}
