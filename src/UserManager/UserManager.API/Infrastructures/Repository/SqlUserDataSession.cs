using System.Data;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace UserManager.API.Infrastructures.Repository;

// 旧版の回帰試験で同じユースケースを SQL の保存先に接続する。
internal sealed class SqlUserDataSession(UserDbContext db) : UserDataSession
{
    internal override Task<T?> FindAsync<T>(string id, Expression<Func<T, bool>> match, CancellationToken ct,
        bool track = true) where T : class =>
        (track ? db.Set<T>() : db.Set<T>().AsNoTracking()).SingleOrDefaultAsync(match, ct);

    internal override Task<List<T>> QueryAsync<T>(Expression<Func<T, bool>> match, CancellationToken ct,
        bool track = false, Func<IQueryable<T>, IQueryable<T>>? order = null)
    {
        var query = (track ? db.Set<T>() : db.Set<T>().AsNoTracking()).Where(match);
        return (order?.Invoke(query) ?? query).ToListAsync(ct);
    }

    internal override Task<int> CountAsync<T>(Expression<Func<T, bool>> match, CancellationToken ct) =>
        db.Set<T>().CountAsync(match, ct);

    internal override void Add<T>(T item) => db.Add(item);
    internal override void Update<T>(T item) => db.Update(item);
    internal override void Remove<T>(T item) => db.Remove(item);
    internal override void Detach<T>(T item) => db.Entry(item).State = EntityState.Detached;
    internal override void Clear() => db.ChangeTracker.Clear();
    internal override bool InTransaction => db.Database.CurrentTransaction is not null;
    internal override bool CanRecheck => db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel == IsolationLevel.Serializable;
    internal override Task SaveChangesAsync(CancellationToken ct) => db.SaveChangesAsync(ct);

    internal override async Task<Transaction> BeginAsync(CancellationToken ct, IsolationLevel isolation) =>
        new SqlTransaction(await db.Database.BeginTransactionAsync(isolation, ct));

    internal override Task LockAsync(string resource, CancellationToken ct, bool shared)
    {
        if (!db.Database.IsSqlServer() && resource == "UserManager:FriendChanges")
            return Task.CompletedTask;
        return db.Database.ExecuteSqlAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource = {resource},
                @LockMode = {(shared ? "Shared" : "Exclusive")}, @LockOwner = 'Transaction', @LockTimeout = 5000;
            IF @result < 0 THROW 51000, N'更新の排他を取得できませんでした。', 1;
            """, ct);
    }

    internal override async Task<DateTime> UtcNowAsync(CancellationToken ct) =>
        DateTime.SpecifyKind(await db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]").SingleAsync(ct),
            DateTimeKind.Utc);

    internal override Task<User?> UserForUpdateAsync(Guid id, CancellationToken ct) =>
        db.UserForUpdate(id).SingleOrDefaultAsync(ct);

    internal Task<UserInvitation?> FindInvitationTokenAsync(byte[] hash, CancellationToken ct) =>
        db.UserInvitations.AsNoTracking().SingleOrDefaultAsync(i => i.TokenHash == hash, ct);

    internal Task<User?> FindNormalizedEmailAsync(string email) =>
        db.Users.FromSql($"SELECT * FROM [Users] WHERE [NormalizedEmail] = UPPER(LTRIM(RTRIM({email})) COLLATE Latin1_General_100_CI_AS_SC) COLLATE Latin1_General_100_BIN2")
            .SingleOrDefaultAsync();

    internal override Task<T?> FindUniqueAsync<T>(string space, string[] key, Expression<Func<T, bool>> match,
        CancellationToken ct, bool track) where T : class => FindAsync("", match, ct, track);

    private sealed class SqlTransaction(IDbContextTransaction transaction) : Transaction
    {
        internal override Task CommitAsync(CancellationToken ct) => transaction.CommitAsync(ct);
        /// <inheritdoc />
        public override ValueTask DisposeAsync() => transaction.DisposeAsync();
    }
}
