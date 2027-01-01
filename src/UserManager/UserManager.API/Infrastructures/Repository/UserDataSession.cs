using System.Data;
using System.Linq.Expressions;

namespace UserManager.API.Infrastructures.Repository;

/// <summary>業務データの読み取り、変更の追跡と確定を同じスコープで扱う。</summary>
public abstract class UserDataSession
{
    /// <summary>主キーで取得する。更新する項目は追跡する。</summary>
    internal abstract Task<T?> FindAsync<T>(string id, Expression<Func<T, bool>> match, CancellationToken ct,
        bool track = true) where T : class;

    /// <summary>条件を保存先で適用して取得する。</summary>
    internal abstract Task<List<T>> QueryAsync<T>(Expression<Func<T, bool>> match, CancellationToken ct,
        bool track = false, Func<IQueryable<T>, IQueryable<T>>? order = null) where T : class;

    internal virtual Task<List<UserInvitation>> ApplicantInvitationsAsync(string issuer, string uid, CancellationToken ct) =>
        QueryAsync((UserInvitation i) => i.CandidateIssuer == issuer && i.CandidateFirebaseUid == uid, ct);

    internal abstract Task<int> CountAsync<T>(Expression<Func<T, bool>> match, CancellationToken ct) where T : class;

    internal virtual Task<User?> UserForUpdateAsync(Guid id, CancellationToken ct) =>
        FindAsync(UserDataKeys.User(id), (User u) => u.UserId == id, ct);

    internal virtual void RequireBefore(DateTime? deadline) { }

    internal Task<User?> UserAsync(Guid id, CancellationToken ct, bool track = true) =>
        FindAsync(UserDataKeys.User(id), (User u) => u.UserId == id, ct, track);

    internal Task<ClaimsSyncState?> ClaimsAsync(Guid id, CancellationToken ct, bool track = true) =>
        FindAsync(UserDataKeys.Claims(id), (ClaimsSyncState s) => s.UserId == id, ct, track);

    internal Task<UserAuditLog?> ReceiptAsync(Guid actor, string action, string operationId, CancellationToken ct) =>
        FindUniqueAsync($"receipt:{UserAuditIdKinds.InternalUserId}", [actor.ToString("D"), action, operationId],
            (UserAuditLog a) => a.IsOperationReceipt && a.ActorIdKind == UserAuditIdKinds.InternalUserId &&
                a.ActorUserId == actor && a.Action == action && a.OperationId == operationId, ct);

    internal Task<UserAuditLog?> ApplicantReceiptAsync(string issuer, string uid, string action, string operationId,
        CancellationToken ct) =>
        FindUniqueAsync($"receipt:{UserAuditIdKinds.FirebaseUid}", [issuer, uid, action, operationId],
            (UserAuditLog a) => a.IsOperationReceipt && a.ActorIdKind == UserAuditIdKinds.FirebaseUid &&
                a.ActorFirebaseIssuer == issuer && a.ActorFirebaseUid == uid && a.Action == action &&
                a.OperationId == operationId, ct);

    internal abstract void Add<T>(T item) where T : class;
    internal abstract void Update<T>(T item) where T : class;
    internal abstract void Remove<T>(T item) where T : class;
    internal abstract void Detach<T>(T item) where T : class;
    internal abstract void Clear();
    internal abstract bool InTransaction { get; }
    internal abstract bool CanRecheck { get; }
    internal abstract Task SaveChangesAsync(CancellationToken ct = default);
    internal abstract Task<Transaction> BeginAsync(CancellationToken ct, IsolationLevel isolation = IsolationLevel.Unspecified);
    internal abstract Task LockAsync(string resource, CancellationToken ct, bool shared = false);
    internal abstract Task<DateTime> UtcNowAsync(CancellationToken ct);
    internal virtual Task<T> ReadConsistentAsync<T>(Func<Task<T>> read, CancellationToken ct) => read();
    internal abstract Task<T?> FindUniqueAsync<T>(string space, string[] key, Expression<Func<T, bool>> match,
        CancellationToken ct, bool track = false) where T : class;

    internal Set<User> Users => new(this);
    internal Set<UserAuditLog> UserAuditLogs => new(this);
    internal Set<UserIdentity> UserIdentities => new(this);
    internal Set<UserInvitation> UserInvitations => new(this);
    internal Set<ClaimsSyncState> ClaimsSyncStates => new(this);
    internal Set<FriendCode> FriendCodes => new(this);
    internal Set<FriendRegistration> FriendRegistrations => new(this);
    internal Set<DocumentVersion> DocumentVersions => new(this);
    internal Set<DocumentAction> DocumentActions => new(this);
    internal Set<InitialDocumentExemption> InitialDocumentExemptions => new(this);
    internal Set<InitialDocumentExemptionRun> InitialDocumentExemptionRuns => new(this);

    internal readonly struct Set<T>(UserDataSession session) where T : class
    {
        internal Task<T?> SingleOrDefaultAsync(Expression<Func<T, bool>> match, CancellationToken ct = default) =>
            SingleAsync(match, ct, track: true);
        internal async Task<T?> SingleAsync(Expression<Func<T, bool>> match, CancellationToken ct, bool track = false) =>
            (await session.QueryAsync(match, ct, track)).SingleOrDefault();
        internal async Task<bool> AnyAsync(Expression<Func<T, bool>> match, CancellationToken ct = default) =>
            (await session.QueryAsync(match, ct, order: q => q.Take(1))).Count != 0;
        internal void Add(T value) => session.Add(value);
        internal void AddRange(IEnumerable<T> values)
        {
            foreach (var value in values)
                session.Add(value);
        }
        internal void Remove(T value) => session.Remove(value);
        internal void Update(T value) => session.Update(value);
    }

    /// <summary>旧版の回帰試験と独立した SQL 保守処理で利用する。</summary>
    public static implicit operator UserDataSession(UserDbContext db) => new SqlUserDataSession(db);

    internal abstract class Transaction : IAsyncDisposable
    {
        internal abstract Task CommitAsync(CancellationToken ct);
        /// <summary>トランザクションのリソースと未確定の変更を解放する。</summary>
        public abstract ValueTask DisposeAsync();
    }
}
