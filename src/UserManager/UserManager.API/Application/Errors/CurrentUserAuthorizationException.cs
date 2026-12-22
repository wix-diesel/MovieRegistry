namespace UserManager.API.Application.Errors;

/// <summary>最新権限を確認できなかった理由。</summary>
public enum CurrentUserAuthorizationFailure
{
    /// <summary>認証されていない、またはトークンが無効・失効済み。</summary>
    Unauthenticated,
    /// <summary>有効な権限または UID の紐付けがない。</summary>
    Forbidden,
    /// <summary>依存サービスの障害で確認できない。</summary>
    Unavailable,
    /// <summary>本人の現在の文書対応状況を確認できない。</summary>
    DocumentsUnavailable
}

/// <summary>トークンや個人情報を含まない最新権限の拒否結果。</summary>
public sealed class CurrentUserAuthorizationException(CurrentUserAuthorizationFailure failure)
    : Exception("現在のユーザー権限を確認できませんでした。")
{
    /// <summary>呼出し元が HTTP ステータスなどへ変換するための分類。</summary>
    public CurrentUserAuthorizationFailure Failure { get; } = failure;
}
