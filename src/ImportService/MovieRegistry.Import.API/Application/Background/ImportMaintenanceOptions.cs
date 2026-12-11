namespace MovieRegistry.Import.API.Application.Background;

/// <summary>インポートの復旧探索と旧入力の清掃間隔の上限を設定します。</summary>
public sealed class ImportMaintenanceOptions
{
    internal static readonly TimeSpan RecoveryInterval = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaximumTimerInterval = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    /// <summary>復旧対象が見つからない場合の探索間隔の上限です。</summary>
    public TimeSpan RecoveryMaxInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>清掃対象が見つからない場合の探索間隔の上限です。</summary>
    public TimeSpan CleanupMaxInterval { get; set; } = TimeSpan.FromMinutes(5);

    internal bool HasValidIntervals() => RecoveryMaxInterval >= RecoveryInterval && RecoveryMaxInterval <= MaximumTimerInterval
        && CleanupMaxInterval >= CleanupInterval && CleanupMaxInterval <= MaximumTimerInterval;
}
