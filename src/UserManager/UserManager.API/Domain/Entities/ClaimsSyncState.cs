namespace UserManager.API.Domain.Entities;

/// <summary>最新の DB 状態へ収束させるために残す外部操作。</summary>
[Flags]
public enum ClaimsSyncActions
{
    /// <summary>操作なし。</summary>
    None = 0,
    /// <summary>Custom Claims の更新。</summary>
    Claims = 1,
    /// <summary>アカウント無効化。</summary>
    Disable = 2,
    /// <summary>アカウント有効化。</summary>
    Enable = 4,
    /// <summary>Refresh Token の失効。</summary>
    Revoke = 8,
}

/// <summary>外部同期の観測状態。</summary>
public static class ClaimsSyncStatuses
{
    /// <summary>同期待ち。</summary>
    public const string Pending = "Pending";
    /// <summary>現在の目標を確認済み。</summary>
    public const string Synced = "Synced";
    /// <summary>明確な失敗。</summary>
    public const string Error = "Error";
    /// <summary>タイムアウトなどにより反映結果が不明。</summary>
    public const string Unknown = "Unknown";
}

/// <summary>プロセス終了後も残す同期予定。過去の Claims payload は保存しない。</summary>
public class ClaimsSyncState
{
    /// <summary>ユーザーの内部 ID（主キー・外部キー）。</summary>
    public Guid UserId { get; set; }
    /// <summary>現在の DB が要求する正のバージョン。</summary>
    public long DesiredVersion { get; set; }
    /// <summary>外部サービスで確認済みのバージョン。未確認なら null。</summary>
    public long? SyncedVersion { get; set; }
    /// <summary>同期の観測状態。</summary>
    public string Status { get; set; } = ClaimsSyncStatuses.Pending;
    /// <summary>最新状態から再評価する保留操作。</summary>
    public ClaimsSyncActions PendingActions { get; set; } = ClaimsSyncActions.Claims;
    /// <summary>最後の試行日時（UTC）。</summary>
    public DateTime? LastAttemptAt { get; set; }
    /// <summary>次回の試行可能日時（UTC）。null は即時対象。</summary>
    public DateTime? NextAttemptAt { get; set; }
    /// <summary>試行回数。</summary>
    public int AttemptCount { get; set; }
    /// <summary>許可したエラーコードのみ。生の例外や秘密値は保存しない。</summary>
    public string? LastErrorCode { get; set; }
    /// <summary>更新日時（UTC）。</summary>
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>競合検出用の SQL Server rowversion。</summary>
    public byte[] RowVersion { get; set; } = [];
}
