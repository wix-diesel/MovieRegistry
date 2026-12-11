namespace UserManager.API.Application.Errors;

/// <summary>
/// 管理ユーザー操作の業務エラー種別。HTTP ステータスへの写像に用いる。
/// </summary>
public enum AdminUserErrorKind
{
    /// <summary>入力検証エラー（400）。</summary>
    Validation,

    /// <summary>重複（409）。</summary>
    Conflict,

    /// <summary>対象不在（404）。</summary>
    NotFound,

    /// <summary>ガード拒否（403）。</summary>
    Forbidden,

    /// <summary>Entra 同期失敗（502）。</summary>
    EntraSync,
}

/// <summary>
/// 管理ユーザー操作の業務エラーを表す例外。<see cref="Kind"/> で HTTP ステータスを決定する。
/// </summary>
public class AdminUserException : Exception
{
    /// <summary>エラー種別。</summary>
    public AdminUserErrorKind Kind { get; }

    public AdminUserException(AdminUserErrorKind kind, string message) : base(message)
    {
        Kind = kind;
    }
}
