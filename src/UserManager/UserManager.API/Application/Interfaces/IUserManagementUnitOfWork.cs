using System.Security.Claims;
using DotNext;

namespace UserManager.API.Application.Interfaces;

/// <summary>同一スコープの追跡中の業務変更・同期予定・成功監査・操作受付を原子的に確定する。</summary>
public interface IUserManagementUnitOfWork
{
    /// <summary>単独の DB トランザクションを所有して確定する。失敗後は追跡状態を破棄し、外部更新を開始しない。</summary>
    Task CommitAsync(UserAuditLog successAudit, byte[] requestHash, CancellationToken ct = default);

    /// <summary>FirebaseHuman で認証された主体と同じ Bearer を検証し、DB 内で管理者権限を再確認してから確定する。</summary>
    Task<Result<bool>> CommitAsFirebaseAdminAsync(ClaimsPrincipal principal, string idToken, UserAuditLog successAudit,
        byte[] requestHash, CancellationToken ct = default);
}
