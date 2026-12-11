namespace MovieCollector.Shared.Enums
{
    /// <summary>
    /// インポートタスクの進捗状態を表す列挙型。
    /// </summary>
    public enum ImportTaskStatus
    {
        /// <summary>タスクが受け付けられ、処理待ちの状態。</summary>
        Ready,

        /// <summary>タスクが処理中の状態。</summary>
        InProgress,

        /// <summary>タスクが正常に完了した状態。</summary>
        Completed,

        /// <summary>タスクの処理中にエラーが発生した状態。</summary>
        Error,

        /// <summary>タスクの状態が不明な状態。</summary>
        Unknown,

        /// <summary>タスクがキャンセルされた状態。</summary>
        Canceled,
    }
}
