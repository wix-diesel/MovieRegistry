using DotNext;
using System.Security.Claims;

namespace UserManager.API.Application.Interfaces;

/// <summary>
/// ユーザーサービスのインターフェース。
/// </summary>
public interface IUserService
{
    /// <summary>認証済み Firebase UID のプロフィールを取得し、必要に応じて最終ログインを記録する。</summary>
    Task<Result<UserDto?>> GetFirebaseProfileAsync(ClaimsIdentity identity, bool recordLogin, CancellationToken ct);

    /// <summary>最新権限を確認済みの本人の連絡先とニックネームを更新する。</summary>
    Task<Result<UserDto?>> UpdateFirebaseProfileAsync(ClaimsIdentity identity, UserUpdateDto input, string? ifMatch, CancellationToken ct);

    /// <summary>最新権限を確認済みの本人のサムネイルを内部 ID のパスに保存する。</summary>
    Task<Result<UserDto?>> UploadFirebaseThumbnailAsync(ClaimsIdentity identity, Stream stream, string contentType, CancellationToken ct);

    /// <summary>
    /// 内部 UserId（PK）でユーザーを取得します。サムネイル配信など内部 ID 指定の導線で使用します。
    /// 未登録の場合は null を返します。
    /// </summary>
    Task<Result<UserDto?>> GetByIdAsync(Guid userId);
}
