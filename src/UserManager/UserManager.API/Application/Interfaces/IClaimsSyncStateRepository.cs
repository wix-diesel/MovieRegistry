namespace UserManager.API.Application.Interfaces;

/// <summary>耐久性のある同期予定を読み取り、同じ業務保存単位へ追加する。</summary>
public interface IClaimsSyncStateRepository
{
    /// <summary>現在の同期予定を追跡付きで取得する。</summary>
    Task<ClaimsSyncState?> GetAsync(Guid userId, CancellationToken ct = default);
    /// <summary>再試行時刻に達した未同期行を最大50件、追跡せず取得する。</summary>
    Task<IReadOnlyList<ClaimsSyncState>> GetDueAsync(DateTime now, int limit = 50, CancellationToken ct = default);
    /// <summary>新規同期予定を追加予約する。ここでは保存しない。</summary>
    void Add(ClaimsSyncState state);
}
