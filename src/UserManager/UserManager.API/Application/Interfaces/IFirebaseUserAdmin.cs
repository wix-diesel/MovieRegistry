using DotNext;

namespace UserManager.API.Application.Interfaces;

/// <summary>対象プロジェクトのFirebaseユーザー管理だけを提供する境界。</summary>
public interface IFirebaseUserAdmin
{
    /// <summary>最新のユーザー状態とCustom Claimsを取得する。</summary>
    Task<Result<FirebaseUserSnapshot>> GetUserAsync(string uid, CancellationToken ct = default);

    /// <summary>Custom Claims全体を置き換える。空の辞書は全削除を表す。</summary>
    Task<Result<bool>> SetCustomClaimsAsync(string uid, IReadOnlyDictionary<string, object> claims, CancellationToken ct = default);

    /// <summary>ユーザーの利用停止または再開を設定する。</summary>
    Task<Result<bool>> SetDisabledAsync(string uid, bool disabled, CancellationToken ct = default);

    /// <summary>更新トークンを失効させる。</summary>
    Task<Result<bool>> RevokeRefreshTokensAsync(string uid, CancellationToken ct = default);

    /// <summary>署名・対象プロジェクト・期限に加え、停止と失効を必ず検証する。</summary>
    Task<Result<FirebaseVerifiedIdentity>> VerifyIdTokenAsync(string idToken, CancellationToken ct = default);
}
