using System.Data;
using System.Data.Common;
using System.Linq.Expressions;
using DotNext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using UserManager.API.Application.Errors;

namespace UserManager.API.Infrastructures.Repository;

internal sealed class CurrentUserSqlStateReader(UserDbContext db, ILogger<CurrentUserSqlStateReader> logger)
    : ICurrentUserStateReader
{
    /// <summary>同じ SQL トランザクション内での権限再確認に必要な分離レベルを確認する。</summary>
    public bool CanRecheckInCurrentTransaction =>
        db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel == IsolationLevel.Serializable;

    /// <summary>Firebase UID から最新の権限判定用状態を取得する。</summary>
    public Task<Result<CurrentUserState?>> ReadByUidAsync(string issuer, string uid, CancellationToken ct) =>
        ReadCurrentAsync(issuer, binding => binding.ExternalUserId == uid, ct);

    /// <summary>内部ユーザー ID から最新の権限判定用状態を取得する。</summary>
    public Task<Result<CurrentUserState?>> ReadByUserIdAsync(string issuer, Guid userId, CancellationToken ct) =>
        ReadCurrentAsync(issuer, binding => binding.UserId == userId, ct);

    private async Task<Result<CurrentUserState?>> ReadCurrentAsync(string issuer,
        Expression<Func<UserIdentity, bool>> match, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            // 毎回 DB から読み、追跡済みの値やプロフィールは取得しない。
            var current = await (
                from binding in db.UserIdentities.AsNoTracking().Where(match)
                where binding.IdentityProvider == "Firebase" && binding.Issuer == issuer && binding.RevokedAt == null
                join user in db.Users on binding.UserId equals user.UserId
                join sync in db.ClaimsSyncStates on user.UserId equals sync.UserId
                select new CurrentUserState(binding.IdentityProvider, binding.Issuer, binding.ExternalUserId, user.UserId,
                    user.Role, user.Status, user.SessionValidAfter, sync.DesiredVersion,
                    sync.SyncedVersion, sync.Status, sync.PendingActions)).SingleOrDefaultAsync(budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            return Result.FromValue(current);
        }
        catch (Exception ex) when (ex is DbException or TimeoutException or InvalidOperationException ||
                                   ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            ct.ThrowIfCancellationRequested();
            logger.LogWarning("最新ユーザー権限のDB照合に失敗しました。");
            return Result.FromException<CurrentUserState?>(new CurrentUserAuthorizationException(CurrentUserAuthorizationFailure.Unavailable));
        }
    }
}
