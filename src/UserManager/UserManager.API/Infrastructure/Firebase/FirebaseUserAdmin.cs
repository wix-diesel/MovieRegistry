using System.Collections.ObjectModel;
using DotNext;
using FirebaseAdmin;
using FirebaseAdmin.Auth;
using UserManager.API.Application.Errors;

namespace UserManager.API.Infrastructure.Firebase;

internal sealed class FirebaseUserAdmin(FirebaseAuth auth, ILogger<FirebaseUserAdmin> logger) : IFirebaseUserAdmin
{
    /// <summary>最新のユーザー状態をSDKから取得する。</summary>
    public Task<Result<FirebaseUserSnapshot>> GetUserAsync(string uid, CancellationToken ct = default) =>
        RunAsync("GetUser", async () =>
        {
            ValidateUid(uid);
            var user = await auth.GetUserAsync(uid, ct).ConfigureAwait(false);
            return new FirebaseUserSnapshot
            {
                Uid = user.Uid,
                Disabled = user.Disabled,
                Email = user.Email,
                EmailVerified = user.EmailVerified,
                CustomClaims = new ReadOnlyDictionary<string, object>(new Dictionary<string, object>(user.CustomClaims)),
                TokensValidAfter = new DateTimeOffset(DateTime.SpecifyKind(user.TokensValidAfterTimestamp, DateTimeKind.Utc))
            };
        }, ct);

    /// <summary>Custom Claims全体を置換する。再試行やversion制御は呼出し元が行う。</summary>
    public Task<Result<bool>> SetCustomClaimsAsync(string uid, IReadOnlyDictionary<string, object> claims, CancellationToken ct = default) =>
        RunAsync("SetClaims", async () =>
        {
            ValidateUid(uid);
            ArgumentNullException.ThrowIfNull(claims);
            await auth.SetCustomUserClaimsAsync(uid, new Dictionary<string, object>(claims), ct).ConfigureAwait(false);
            return true;
        }, ct);

    /// <summary>Firebase側の停止・再開を設定する。</summary>
    public Task<Result<bool>> SetDisabledAsync(string uid, bool disabled, CancellationToken ct = default) =>
        RunAsync("SetDisabled", async () =>
        {
            ValidateUid(uid);
            await auth.UpdateUserAsync(new UserRecordArgs { Uid = uid, Disabled = disabled }, ct).ConfigureAwait(false);
            return true;
        }, ct);

    /// <summary>更新トークンを失効する。既存IDトークンの確認にはcheckRevokedが必要。</summary>
    public Task<Result<bool>> RevokeRefreshTokensAsync(string uid, CancellationToken ct = default) =>
        RunAsync("Revoke", async () =>
        {
            ValidateUid(uid);
            await auth.RevokeRefreshTokensAsync(uid, ct).ConfigureAwait(false);
            return true;
        }, ct);

    /// <summary>停止・失効確認を省略せずIDトークンを検証する。</summary>
    public Task<Result<FirebaseVerifiedIdentity>> VerifyIdTokenAsync(string idToken, CancellationToken ct = default) =>
        RunAsync("VerifyRevoked", async () =>
        {
            if (string.IsNullOrWhiteSpace(idToken) || idToken.Length > 16 * 1024)
                throw new ArgumentException();
            var token = await auth.VerifyIdTokenAsync(idToken, checkRevoked: true, cancellationToken: ct).ConfigureAwait(false);
            // .NET SDKのcheckRevokedに停止確認を依存させず、最新の停止状態も明示的に拒否する。
            var user = await auth.GetUserAsync(token.Uid, ct).ConfigureAwait(false);
            if (user.Disabled) throw new FirebaseAdminOperationException(FirebaseAdminFailure.UserDisabled);
            if (!token.Claims.TryGetValue("auth_time", out var authTime) || authTime is not long seconds)
                throw new FirebaseAdminOperationException(FirebaseAdminFailure.InvalidToken);
            if (seconds is < 0 or > 253_402_300_799)
                throw new FirebaseAdminOperationException(FirebaseAdminFailure.InvalidToken);
            if (seconds < new DateTimeOffset(DateTime.SpecifyKind(user.TokensValidAfterTimestamp, DateTimeKind.Utc)).ToUnixTimeSeconds())
                throw new FirebaseAdminOperationException(FirebaseAdminFailure.TokenRevoked);
            if (user.Uid != token.Uid)
                throw new FirebaseAdminOperationException(FirebaseAdminFailure.InvalidToken);
            return new FirebaseVerifiedIdentity
            {
                Uid = user.Uid,
                AuthenticatedAt = DateTimeOffset.FromUnixTimeSeconds(seconds),
                Email = user.Email,
                EmailVerified = user.EmailVerified,
                Providers = user.ProviderData.Select(provider =>
                    new FirebaseLinkedProvider(provider.ProviderId, provider.Uid, provider.Email)).ToArray()
            };
        }, ct);

    private async Task<Result<T>> RunAsync<T>(string operation, Func<Task<T>> action, CancellationToken ct)
    {
        try
        {
            ct.ThrowIfCancellationRequested();
            return Result.FromValue(await action().ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 外部例外を保持せず、呼出し元のキャンセルだけを伝える。
            throw new OperationCanceledException(ct);
        }
        catch (Exception ex)
        {
            var failure = ex switch
            {
                FirebaseAdminOperationException safe => safe.Failure,
                FirebaseAuthException { AuthErrorCode: AuthErrorCode.UserNotFound } => FirebaseAdminFailure.UserNotFound,
                FirebaseAuthException { AuthErrorCode: AuthErrorCode.RevokedIdToken } => FirebaseAdminFailure.TokenRevoked,
                FirebaseAuthException { AuthErrorCode: AuthErrorCode.ExpiredIdToken or AuthErrorCode.InvalidIdToken } => FirebaseAdminFailure.InvalidToken,
                FirebaseException { ErrorCode: ErrorCode.PermissionDenied or ErrorCode.Unauthenticated } => FirebaseAdminFailure.PermissionDenied,
                ArgumentException => FirebaseAdminFailure.InvalidArgument,
                _ => FirebaseAdminFailure.Unavailable
            };
            logger.LogWarning("Firebase管理操作が失敗しました。Operation={Operation}, Failure={Failure}", operation, failure);
            return Result.FromException<T>(new FirebaseAdminOperationException(failure));
        }
    }

    private static void ValidateUid(string uid)
    {
        if (string.IsNullOrWhiteSpace(uid) || uid.Length > 128) throw new ArgumentException();
    }
}
