namespace UserManager.API.Application.DTOs;

/// <summary>一人分の同期実行結果。Firebase の入力値や例外は含めない。</summary>
public enum ClaimsSyncOutcome
{
    /// <summary>最新の外部状態を確認し、同期完了を記録した。</summary>
    Synced,
    /// <summary>同期予定がないか、既に完了している。</summary>
    NoWork,
    /// <summary>次回試行時刻に達していない。</summary>
    Deferred,
    /// <summary>別の接続が同じ UID を同期中。</summary>
    Busy,
    /// <summary>確認中に DB の目標や紐付けが変わった。</summary>
    Superseded,
    /// <summary>明確な障害を記録した。</summary>
    Error,
    /// <summary>外部書き込みの結果が未確認であることを記録した。</summary>
    Unknown,
}
