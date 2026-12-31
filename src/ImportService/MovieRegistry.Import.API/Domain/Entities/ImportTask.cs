using MovieCollector.Shared.Enums;

namespace MovieRegistry.Import.API.Domain.Entities;

/// <summary>
/// 映画インポートタスクを表すエンティティ。
/// </summary>
public class ImportTask
{
    /// <summary>タスクを一意に識別する GUID。</summary>
    public Guid TaskId { get; set; }

    /// <summary>タスクの進捗状態。</summary>
    public ImportTaskStatus Status { get; set; }

    /// <summary>インポート成功件数（完了時のみ設定）。</summary>
    public int? SuccessCount { get; set; }

    /// <summary>インポート失敗件数（完了時のみ設定）。</summary>
    public int? FailureCount { get; set; }

    /// <summary>インポートスキップ件数（完了時のみ設定）。</summary>
    public int? SkipCount { get; set; }

    /// <summary>各アイテムの登録結果を JSON シリアライズした文字列（完了時のみ設定）。</summary>
    public string? Results { get; set; }

    /// <summary>放送予定ジョブの入力元、件数、処理方針。</summary>
    public string? BroadcastReceipt { get; set; }

    /// <summary>放送予定の登録時に新規追加した映画数。</summary>
    public int? BroadcastMovieCount { get; set; }

    /// <summary>旧ペイロードのファイル参照。SQL に保存した入力は空文字列。</summary>
    public string PayloadFilePath { get; set; } = string.Empty;

    /// <summary>タスクが作成された日時 (UTC)。</summary>
    public DateTime CreatedAt { get; set; }

    /// <summary>タスクが最後に更新された日時 (UTC)。</summary>
    public DateTime UpdatedAt { get; set; }

    /// <summary>タスクの処理が開始された日時 (UTC)。InProgress になったタイミングで設定される。</summary>
    public DateTime? StartedAt { get; set; }

    /// <summary>タスクの処理が終了した日時 (UTC)。Completed または Error になったタイミングで設定される。</summary>
    public DateTime? CompletedAt { get; set; }

    /// <summary>旧 Entra モードで保存した依頼者 ID。過去データとの照合のため保持する。</summary>
    public Guid? RequestedByUserId { get; set; }

    /// <summary>受付時または旧データの照合で確認した依頼者の種別。</summary>
    public ImportTaskActorKind ActorKind { get; set; }

    /// <summary>人間の依頼者の内部ユーザー ID。</summary>
    public Guid? RequestedByAppUserId { get; set; }

    /// <summary>サービスの依頼者のクライアント ID。</summary>
    public Guid? RequestedByClientId { get; set; }

    /// <summary>Firebase で受付時に確認した権限バージョン。旧タスクは null。</summary>
    public long? RequestedClaimsVersion { get; set; }

    /// <summary>処理中のワーカーを識別する実行権トークン。</summary>
    public Guid? ProcessingLeaseId { get; set; }

    /// <summary>処理リースを取得した回数。</summary>
    public int ExecutionCount { get; set; }

    /// <summary>現在の起動要求を識別するトークン。</summary>
    public Guid? LaunchReservationId { get; set; }

    /// <summary>次の起動を要求できる時刻。</summary>
    public DateTime? LaunchRetryAt { get; set; }

    /// <summary>処理結果が確定するまでに連続して発生した一時障害の回数。</summary>
    public int ConsecutiveFailures { get; set; }

    /// <summary>外部サービスの応答に従い処理を再開できる時刻。</summary>
    public DateTime? ResumeAfter { get; set; }

    /// <summary>起動要求が失敗したか、結果が不明であることを示す。</summary>
    public string? LaunchState { get; set; }

    /// <summary>入力の総処理単位数。</summary>
    public int? TotalCount { get; set; }

    /// <summary>結果を確定した処理単位数。</summary>
    public int ProcessedCount { get; set; }

    /// <summary>ワーカーが更新し続ける実行権の有効期限。</summary>
    public DateTime? ProcessingLeaseExpiresAt { get; set; }
}
