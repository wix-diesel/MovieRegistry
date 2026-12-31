namespace MovieCollector.Shared.DTOs
{
    /// <summary>
    /// インポートタスクの進捗確認レスポンス DTO。
    /// </summary>
    public sealed class ImportTaskStatusResponseDto
    {
        /// <summary>タスク ID。</summary>
        public Guid TaskId { get; set; }

        /// <summary>タスクの進捗状態。</summary>
        public Enums.ImportTaskStatus Status { get; set; }

        /// <summary>インポート成功件数（Completed の場合のみ設定）。</summary>
        public int? SuccessCount { get; set; }

        /// <summary>インポート失敗件数（Completed の場合のみ設定）。</summary>
        public int? FailureCount { get; set; }

        /// <summary>インポートスキップ件数（Completed の場合のみ設定）。</summary>
        public int? SkipCount { get; set; }

        /// <summary>処理対象の総件数。件数の計算前は null。</summary>
        public int? TotalCount { get; set; }

        /// <summary>永続化済みの処理件数。</summary>
        public int ProcessedCount { get; set; }

        /// <summary>受付待ちや中断など、進行中の状態の詳細。</summary>
        public string? ExecutionState { get; set; }

        /// <summary>依頼者が現在再実行を要求できるか。</summary>
        public bool CanRetry { get; set; }

        /// <summary>各アイテムの登録結果一覧（Completed の場合のみ設定）。</summary>
        public IReadOnlyList<ImportItemResultDto>? Results { get; set; }

        /// <summary>放送予定ジョブの受付情報。</summary>
        public BroadcastImportReceipt? Broadcast { get; set; }

        /// <summary>放送予定の登録時に追加した映画数。</summary>
        public int? BroadcastMovieCount { get; set; }

        /// <summary>放送予定の行別結果。</summary>
        public IReadOnlyList<BroadcastImportRowResult>? BroadcastRows { get; set; }

        /// <summary>タスクが作成された日時 (UTC)。</summary>
        public DateTime CreatedAt { get; set; }

        /// <summary>タスクが最後に更新された日時 (UTC)。</summary>
        public DateTime UpdatedAt { get; set; }

        /// <summary>タスクの処理が開始された日時 (UTC)。InProgress になったタイミングで設定される。</summary>
        public DateTime? StartedAt { get; set; }

        /// <summary>タスクの処理が終了した日時 (UTC)。Completed または Error になったタイミングで設定される。</summary>
        public DateTime? CompletedAt { get; set; }

        /// <summary>インポートを指示したユーザーの ID（GUID）。認証なしでリクエストされた場合は null。</summary>
        public Guid? RequestedByUserId { get; set; }
    }
}
