using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace UserManager.API.Infrastructures.Repository;

internal sealed record ClaimsSyncTarget(ClaimsSyncState State, User User, UserIdentity? Identity, bool ResumeRequested);

internal sealed class ClaimsSyncExecutionRepository(DbContextOptions<UserDbContext> options) : IClaimsSyncPersistence
{
    internal static IQueryable<UserAuditLog> ResumeReceipts(UserDbContext db, Guid userId) => db.UserAuditLogs
        .Where(audit => audit.TargetUserId == userId && audit.IsOperationReceipt &&
            audit.Action == UserAuditActions.StatusChange &&
            audit.BeforeState == UserStatuses.Suspended && audit.AfterState == UserStatuses.Active);

    IClaimsSyncSession IClaimsSyncPersistence.CreateSession() => CreateSession();

    internal Session CreateSession()
    {
        var db = new UserDbContext(options);
        try
        {
            // 切断後の透過的な再接続でロックなしの処理を継続しない。物理切断で必ずロックを解放する。
            var connectionString = new SqlConnectionStringBuilder(db.Database.GetConnectionString())
            {
                Pooling = false,
                ConnectRetryCount = 0,
                Enlist = false,
            };
            db.Database.SetDbConnection(new SqlConnection(connectionString.ConnectionString), contextOwnsConnection: true);
            db.Database.SetCommandTimeout(5);
            return new Session(db);
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    internal sealed class Session(UserDbContext db) : IClaimsSyncSession
    {
        /// <inheritdoc />
        public Task OpenAsync(CancellationToken ct) => db.Database.OpenConnectionAsync(ct);

        /// <inheritdoc />
        public Task<ClaimsSyncTarget?> ReadAsync(Guid userId, CancellationToken ct)
        {
            var resumeReceipts = ResumeReceipts(db, userId);
            return (from state in db.ClaimsSyncStates.AsNoTracking()
             where state.UserId == userId
             join user in db.Users.AsNoTracking() on state.UserId equals user.UserId
             from identity in ActiveIdentities(userId).DefaultIfEmpty()
             select new ClaimsSyncTarget(state, user, identity, user.Status == UserStatuses.PendingActivation &&
                 resumeReceipts.Any(audit => audit.DesiredVersion == state.DesiredVersion))).SingleOrDefaultAsync(ct);
        }

        /// <inheritdoc />
        public async Task<bool> TryLockAsync(string issuer, string uid, CancellationToken ct)
        {
            var resource = "ClaimsSync:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{issuer}\n{uid}")));
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandTimeout = 5;
            command.CommandText = """
                DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource = @resource, @LockMode = 'Exclusive',
                    @LockOwner = 'Session', @LockTimeout = 0;
                SELECT @result;
                """;
            command.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = resource });
            return await command.ExecuteScalarAsync(ct) switch
            {
                0 or 1 => true,
                -1 => false,
                _ => throw new InvalidOperationException("同期の排他を取得できませんでした。"),
            };
        }

        /// <inheritdoc />
        public async Task<bool> SaveAsync(ClaimsSyncTarget target, CancellationToken ct)
        {
            var state = target.State;
            var active = ActiveIdentities(state.UserId);
            var unchangedIdentity = target.Identity is { } identity
                ? active.Where(i => i.Id == identity.Id && i.Issuer == identity.Issuer && i.ExternalUserId == identity.ExternalUserId)
                : active;

            var activate = target.ResumeRequested && state.Status == ClaimsSyncStatuses.Synced;
            // ネットワーク呼び出し中はトランザクションを開かない。再開時は同期確定と Active への遷移をまとめる。
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
            var count = await db.ClaimsSyncStates
                .Where(s => s.UserId == state.UserId && s.DesiredVersion == state.DesiredVersion && s.RowVersion == state.RowVersion)
                .Where(s => db.Users.Any(u => u.UserId == s.UserId && u.RowVersion == target.User.RowVersion))
                .Where(s => unchangedIdentity.Any() == (target.Identity != null))
                .ExecuteUpdateAsync(update => update
                    .SetProperty(s => s.Status, state.Status)
                    .SetProperty(s => s.SyncedVersion, state.SyncedVersion)
                    .SetProperty(s => s.PendingActions, state.PendingActions)
                    .SetProperty(s => s.AttemptCount, state.AttemptCount)
                    .SetProperty(s => s.LastAttemptAt, state.LastAttemptAt)
                    .SetProperty(s => s.NextAttemptAt, state.NextAttemptAt)
                    .SetProperty(s => s.LastErrorCode, state.LastErrorCode)
                    .SetProperty(s => s.UpdatedAt, state.UpdatedAt), ct);
            if (count == 0)
                return false;

            if (activate && await db.Users
                    .Where(u => u.UserId == state.UserId && u.RowVersion == target.User.RowVersion && unchangedIdentity.Any())
                    .ExecuteUpdateAsync(update => update
                        .SetProperty(u => u.Status, UserStatuses.Active)
                        .SetProperty(u => u.UpdatedAt, state.UpdatedAt), ct) == 0)
                return false;

            var rowVersion = await db.ClaimsSyncStates.Where(s => s.UserId == state.UserId)
                .Select(s => s.RowVersion).SingleAsync(ct);
            await tx.CommitAsync(ct);
            state.RowVersion = rowVersion;
            return true;
        }

        private IQueryable<UserIdentity> ActiveIdentities(Guid userId) => db.UserIdentities.AsNoTracking()
            .Where(i => i.UserId == userId && i.IdentityProvider == "Firebase" && i.RevokedAt == null);

        /// <summary>専用接続を閉じ、セッションの UID ロックを解放する。</summary>
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }
}
