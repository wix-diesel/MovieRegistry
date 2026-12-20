using System.Data;
using System.Data.Common;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using DotNext;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Services;

namespace UserManager.API.Infrastructures.Repository;

/// <summary>成功監査の受付フラグと一意制約により、業務操作の二重確定を防ぐ。</summary>
public class UserManagementUnitOfWork(UserDbContext context, CurrentUserResolver? currentUser = null) : IUserManagementUnitOfWork
{
    /// <inheritdoc />
    public Task CommitAsync(UserAuditLog successAudit, byte[] requestHash, CancellationToken ct = default)
        => CommitCoreAsync(successAudit, requestHash, IsolationLevel.Unspecified, null, ct);

    /// <inheritdoc />
    public async Task<Result<bool>> CommitAsFirebaseAdminAsync(ClaimsPrincipal principal, string idToken,
        UserAuditLog successAudit, byte[] requestHash, CancellationToken ct = default)
    {
        try
        {
            var actor = currentUser is null
                ? CurrentUserResolver.Denied(CurrentUserAuthorizationFailure.Unavailable)
                : await currentUser.ResolveAsync(principal, idToken, new FirebaseHumanCurrentRequirement(AppRoles.Admin), ct);
            EnsureActor(actor, successAudit);

            // Firebase の通信はトランザクションの外で完了させる。DB の読み取りロックは確定まで維持する。
            await CommitCoreAsync(successAudit, requestHash, IsolationLevel.Serializable,
                async () => EnsureActor(await currentUser!.RecheckAdminAsync(principal, ct), successAudit), ct);
            return Result.FromValue(true);
        }
        catch (CurrentUserAuthorizationException ex)
        {
            context.ChangeTracker.Clear();
            return Result.FromException<bool>(ex);
        }
        catch (Exception ex) when (ex is DbException or TimeoutException)
        {
            context.ChangeTracker.Clear();
            ct.ThrowIfCancellationRequested();
            return Result.FromException<bool>(new CurrentUserAuthorizationException(CurrentUserAuthorizationFailure.Unavailable));
        }
        catch
        {
            context.ChangeTracker.Clear();
            throw;
        }
    }

    // Firebase の失効は HumanAdminCurrent が確認済み。ロック取得後に DB から認可を取り直す。
    internal Task<Result<T>> ExecuteAsVerifiedFirebaseAdminAsync<T>(
        ClaimsPrincipal principal, Func<Guid, Task<Result<T>>> operation, CancellationToken ct, Guid? invitationId = null)
        => ExecuteAdminChangeAsync(async () =>
        {
            var actor = currentUser is null
                ? CurrentUserResolver.Denied(CurrentUserAuthorizationFailure.Unavailable)
                : await currentUser.RecheckAdminAsync(principal, ct);
            return actor.IsSuccessful
                ? await operation(actor.Value)
                : Result.FromException<T>(actor.Error!);
        }, ct, invitationId);

    internal Task<Result<T>> ExecuteAsInviterAsync<T>(
        ClaimsPrincipal principal, Func<Guid, Task<Result<T>>> operation, CancellationToken ct)
        => ExecuteAdminChangeAsync(async () =>
        {
            var actor = currentUser is null
                ? CurrentUserResolver.Denied(CurrentUserAuthorizationFailure.Unavailable)
                : await currentUser.RecheckAsync(principal, AppRoles.User, ct);
            if (!actor.IsSuccessful)
                return Result.FromException<T>(actor.Error!);

            if (!await context.Users.AnyAsync(user => user.UserId == actor.Value && user.CanInvite &&
                user.Role != AppRoles.Admin && user.Status == UserStatuses.Active, ct))
                return Result.FromException<T>(new FirebaseAdminUserError(
                    FirebaseAdminUserErrorKind.Forbidden, "invitation_permission_required"));
            return await operation(actor.Value);
        }, ct);

    internal Task<Result<T>> ExecuteAdminChangeAsync<T>(Func<Task<Result<T>>> operation, CancellationToken ct,
        Guid? invitationId = null)
        => ExecuteChangeAsync(IsolationLevel.Serializable, async () =>
        {
            // 同じ招待の受諾を待つ間は管理操作全体のロックを保持しない。
            if (invitationId is { } id)
                await LockInvitationAsync(id, ct);
            await LockAdminChangesAsync(ct);
            return await operation();
        }, ct);

    internal Task<Result<T>> ExecuteInvitationRegistrationAsync<T>(string issuer, string uid,
        Func<Task<Result<T>>> operation, CancellationToken ct)
        => ExecuteChangeAsync(IsolationLevel.ReadCommitted, async () =>
        {
            // 同じ UID の操作受付は招待が異なっても直列化する。
            var applicant = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{issuer}\n{uid}")));
            await LockAsync($"UserManager:Applicant:{applicant}", ct);
            return await operation();
        }, ct);

    internal Task<Result<T>> ExecuteFriendChangeAsync<T>(Func<Task<Result<T>>> operation, CancellationToken ct)
        => ExecuteChangeAsync(IsolationLevel.Serializable, async () =>
        {
            // 双方向の同時登録・解除とコードの再発行が競合しないようにする。
            if (context.Database.IsSqlServer())
                await LockAsync("UserManager:FriendChanges", ct);
            return await operation();
        }, ct);

    internal Task LockInvitationAsync(Guid id, CancellationToken ct) =>
        LockAsync($"UserManager:Invitation:{id:D}", ct);

    private async Task<Result<T>> ExecuteChangeAsync<T>(IsolationLevel isolation, Func<Task<Result<T>>> operation,
        CancellationToken ct)
    {
        try
        {
            await using var transaction = await context.Database.BeginTransactionAsync(isolation, ct);
            var result = await operation();
            if (!result.IsSuccessful)
                return result;

            await context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            return Result.FromException<T>(ex);
        }
        catch (Exception ex) when (isolation == IsolationLevel.ReadCommitted && IsRegistrationConflict(ex))
        {
            ct.ThrowIfCancellationRequested();
            return Result.FromException<T>(new DbUpdateConcurrencyException("別の登録と競合しました。", ex));
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or InvalidOperationException)
        {
            ct.ThrowIfCancellationRequested();
            return Result.FromException<T>(new FirebaseAdminUserError(FirebaseAdminUserErrorKind.Unavailable, "database_unavailable"));
        }
        finally
        {
            context.ChangeTracker.Clear();
        }
    }

    private static bool IsRegistrationConflict(Exception error) =>
        error is SqlException { Number: 1205 } or DbUpdateException
            { InnerException: SqlException { Number: 1205 or 2601 or 2627 } };

    private Task LockAdminChangesAsync(CancellationToken ct) => LockAsync("UserManager:AdminChanges", ct);

    /// <summary>操作記録は共有、版の登録・取消は排他で、同じ文書種別をロックする。</summary>
    internal static Task LockDocumentVersionAsync(UserDbContext db, string kind, CancellationToken ct, bool shared = false)
        => LockAsync(db, $"UserManager:DocumentVersions:{kind}", shared ? "Shared" : "Exclusive", ct);

    private Task LockAsync(string resource, CancellationToken ct) => LockAsync(context, resource, "Exclusive", ct);

    private static Task LockAsync(UserDbContext db, string resource, string mode, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
        DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource = {resource},
            @LockMode = {mode}, @LockOwner = 'Transaction', @LockTimeout = 5000;
        IF @result < 0 THROW 51000, N'更新の排他を取得できませんでした。', 1;
        """, ct);

    private static void EnsureActor(Result<Guid> actor, UserAuditLog audit)
    {
        if (!actor.IsSuccessful)
            throw actor.Error!;
        if (actor.Value != audit.ActorUserId)
            throw new CurrentUserAuthorizationException(CurrentUserAuthorizationFailure.Forbidden);
    }

    private async Task CommitCoreAsync(UserAuditLog successAudit, byte[] requestHash, IsolationLevel isolation,
        Func<Task>? recheck, CancellationToken ct)
    {
        if (context.Database.CurrentTransaction is not null)
            throw new InvalidOperationException("業務確定境界は独立したトランザクションを所有します。");

        AddOperationReceipt(successAudit, requestHash);
        try
        {
            await using var transaction = await context.Database.BeginTransactionAsync(isolation, ct);
            if (recheck is not null)
            {
                await LockAdminChangesAsync(ct);
                await recheck();
            }
            await context.SaveChangesAsync(acceptAllChangesOnSuccess: false, cancellationToken: ct);
            await transaction.CommitAsync(ct);
            context.ChangeTracker.AcceptAllChanges();
        }
        catch
        {
            // ロールバック済みの同期予定や成功監査を、後続の保存で再確定させない。
            context.ChangeTracker.Clear();
            throw;
        }
    }

    internal void AddOperationReceipt(UserAuditLog successAudit, byte[] requestHash)
        => AddOperationReceipt(successAudit, requestHash, UserAuditIdKinds.InternalUserId);

    internal void AddMaintenanceReceipt(UserAuditLog successAudit, byte[] requestHash)
        => AddOperationReceipt(successAudit, requestHash, UserAuditIdKinds.MaintenanceOperator);

    private void AddOperationReceipt(UserAuditLog successAudit, byte[] requestHash, string actorKind)
    {
        ArgumentNullException.ThrowIfNull(successAudit);
        ArgumentNullException.ThrowIfNull(requestHash);
        if (requestHash.Length != 32 || successAudit.Result != UserAuditResults.Success
            || successAudit.ActorIdKind != actorKind
            || successAudit.TargetIdKind != UserAuditIdKinds.InternalUserId
            || successAudit.ActorUserId == Guid.Empty
            || string.IsNullOrWhiteSpace(successAudit.Action)
            || string.IsNullOrWhiteSpace(successAudit.OperationId)
            || successAudit.OperationId.Length > 64
            || successAudit.OperationId != successAudit.OperationId.Trim())
            throw new ArgumentException("成功監査と操作受付には実行者の ID 種別と ID、対象の内部 ID、操作 ID、32 バイトの入力ハッシュが必要です。");
        successAudit.IsOperationReceipt = true;
        successAudit.RequestHash = requestHash.ToArray();
        context.UserAuditLogs.Add(successAudit);
    }
}
