using System.Data.Common;
using DotNext;
using UserManager.API.Application.Errors;

namespace UserManager.API.Infrastructures.Repository;

internal sealed class CurrentUserCosmosStateReader(UserDataSession db, ILogger<CurrentUserCosmosStateReader> logger)
    : ICurrentUserStateReader
{
    /// <summary>同じ業務トランザクション内で最新権限を再確認できるかを示す。</summary>
    public bool CanRecheckInCurrentTransaction => db.CanRecheck;

    /// <summary>Firebase UID で最新権限の状態を取得する。</summary>
    public Task<Result<CurrentUserState?>> ReadByUidAsync(string issuer, string uid, CancellationToken ct) =>
        ReadAsync(issuer, token => CosmosIdentityRepository.FindByUidAsync(db, issuer, uid, token, active: true), ct);

    /// <summary>内部ユーザー ID で最新権限の状態を取得する。</summary>
    public Task<Result<CurrentUserState?>> ReadByUserIdAsync(string issuer, Guid userId, CancellationToken ct) =>
        ReadAsync(issuer, token => CosmosIdentityRepository.FindForUserAsync(db, userId, token), ct);

    private async Task<Result<CurrentUserState?>> ReadAsync(string issuer,
        Func<CancellationToken, Task<UserIdentity?>> readBinding, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(5));
        var token = budget.Token;
        try
        {
            return Result.FromValue(await db.ReadConsistentAsync(async () =>
            {
                var binding = await readBinding(token);
                if (binding is null || binding.Issuer != issuer)
                    return null;
                var id = binding.UserId;
                var user = await db.FindAsync(UserDataKeys.User(id), (User u) => u.UserId == id, token, track: false);
                var sync = await db.FindAsync(UserDataKeys.Claims(id), (ClaimsSyncState s) => s.UserId == id, token, track: false);
                return user is null || sync is null ? null :
                    new CurrentUserState(binding.IdentityProvider, binding.Issuer, binding.ExternalUserId, id,
                        user.Role, user.Status, user.SessionValidAfter, sync.DesiredVersion,
                        sync.SyncedVersion, sync.Status, sync.PendingActions);
            }, token));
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
