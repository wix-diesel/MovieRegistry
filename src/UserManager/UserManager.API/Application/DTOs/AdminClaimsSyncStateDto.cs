namespace UserManager.API.Application.DTOs;

/// <summary>管理 API が返すユーザーの Claims 同期状態。</summary>
/// <param name="DesiredVersion">同期の目標バージョン。</param>
/// <param name="SyncedVersion">最後に確認したバージョン。</param>
/// <param name="Status">同期の観測状態。予定を持たない既存ユーザーは NotConfigured。</param>
/// <param name="PendingActions">現在残っている外部操作。</param>
/// <param name="LastError">同期サービスが記録した固定エラーコード。</param>
public sealed record AdminClaimsSyncStateDto(
    long? DesiredVersion, long? SyncedVersion, string Status, ClaimsSyncActions PendingActions, string? LastError)
{
    internal static AdminClaimsSyncStateDto From(ClaimsSyncState? state) => state is null
        ? new(null, null, "NotConfigured", ClaimsSyncActions.None, null)
        : new(state.DesiredVersion, state.SyncedVersion, state.Status, state.PendingActions, state.LastErrorCode);

    internal bool IsSynced => Status == ClaimsSyncStatuses.Synced
        && SyncedVersion == DesiredVersion && PendingActions == ClaimsSyncActions.None;
}
