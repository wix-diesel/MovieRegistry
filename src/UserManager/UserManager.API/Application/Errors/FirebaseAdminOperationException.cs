namespace UserManager.API.Application.Errors;

/// <summary>外部例外や入力を含めず、呼出し元が判断できる障害種別。</summary>
public enum FirebaseAdminFailure
{
    /// <summary>UIDやClaimsなどの入力が不正。</summary>
    InvalidArgument,
    /// <summary>対象ユーザーが存在しない。</summary>
    UserNotFound,
    /// <summary>トークンが不正または期限切れ。</summary>
    InvalidToken,
    /// <summary>セッションが失効済み。</summary>
    TokenRevoked,
    /// <summary>Firebase側でユーザーが停止中。</summary>
    UserDisabled,
    /// <summary>資格情報やIAM権限を確認する必要がある。</summary>
    PermissionDenied,
    /// <summary>外部接続や未分類の障害。書込み結果は未確定として扱う。</summary>
    Unavailable
}

/// <summary>秘密値を含むSDK例外を外へ渡さない管理操作のエラー。</summary>
public sealed class FirebaseAdminOperationException : Exception
{
    /// <summary>固定の種別だけでエラーを作成する。元例外は保持しない。</summary>
    public FirebaseAdminOperationException(FirebaseAdminFailure failure)
        : base($"Firebase管理操作に失敗しました。分類: {failure}。") => Failure = failure;

    /// <summary>安全に記録できる障害種別。</summary>
    public FirebaseAdminFailure Failure { get; }
}
