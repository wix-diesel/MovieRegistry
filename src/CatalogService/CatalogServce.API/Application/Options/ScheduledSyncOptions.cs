namespace MovieRegistry.Catalog.API.Application.Options;

/// <summary>
/// カタログ同期の有効化と API ホストでの実行契機を設定します。
/// </summary>
public abstract class ScheduledSyncOptions
{
    /// <summary>同期を有効にするかどうか。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>API ホスト内で周期同期を実行するかどうか。</summary>
    public bool PollingEnabled { get; set; } = true;

    /// <summary>周期同期が有効な場合に、最初の周期を待たず起動時に実行するかどうか。</summary>
    public bool RunOnStartup { get; set; } = true;

    /// <summary>設定を正規化した同期周期。</summary>
    public abstract TimeSpan NormalizedPollingInterval { get; }
}
