using System.Data;
using System.Data.Common;
using System.Linq.Expressions;
using System.Net;
using System.Text;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using UserManager.Cosmos;
using User = UserManager.API.Domain.Entities.User;

namespace UserManager.API.Infrastructures.Repository;

internal sealed class CosmosUserDataSession(CosmosStateStore store, TimeProvider clock) : UserDataSession
{
    private readonly Dictionary<string, Entry> entries = new(StringComparer.Ordinal);
    private GuardSnapshot? transaction;
    private DateTime? validUntil;

    internal override bool InTransaction => transaction is not null;
    internal override bool CanRecheck => InTransaction;

    internal override async Task<T?> FindAsync<T>(string id, Expression<Func<T, bool>> match, CancellationToken ct,
        bool track = true) where T : class
    {
        if (track && entries.TryGetValue(id, out var entry))
            return entry.Removed ? null : (T)entry.Value;
        var document = await ReadAsync<Document<T>>(id, ct);
        return document is null ? null : Materialize(document, track);
    }

    internal override async Task<T?> FindUniqueAsync<T>(string space, string[] key, Expression<Func<T, bool>> match,
        CancellationToken ct, bool track) where T : class
    {
        var id = new UserDataKeys.UniqueKey(space, key).Id;
        var reservation = await ReadAsync<Document<Reservation>>(id, ct);
        if (reservation is null)
            return null;
        Validate(reservation, "reservation");
        if (!reservation.Value.Key.SequenceEqual(key, StringComparer.Ordinal))
            throw new StoreUnavailableException();
        var found = await FindAsync(reservation.Value.Target, match, ct, track);
        if (found is null || !UserDataKeys.Reservations(found).Any(value =>
                value.Space == space && value.Parts.SequenceEqual(key, StringComparer.Ordinal)))
            throw new StoreUnavailableException();

        // 呼出し元の条件には失効等の絞り込みも含まれる。
        return match.Compile()(found) ? found : null;
    }

    internal override async Task<List<T>> QueryAsync<T>(Expression<Func<T, bool>> match, CancellationToken ct,
        bool track = false, Func<IQueryable<T>, IQueryable<T>>? order = null)
    {
        var query = Filter(match);
        try
        {
            var found = await store.QueryAsync<Document<T>>(q =>
            {
                var filtered = query(q);
                if (order is null)
                    return filtered;
                var source = Enumerable.Empty<T>().AsQueryable();
                return filtered.Provider.CreateQuery<Document<T>>(BindOrdering<T>(order(source).Expression, filtered.Expression));
            }, ct);
            return found.Select(d => Materialize(d, track)).ToList();
        }
        catch (CosmosException ex)
        {
            throw new StoreUnavailableException(ex);
        }
    }

    internal override async Task<List<UserInvitation>> ApplicantInvitationsAsync(string issuer, string uid, CancellationToken ct)
    {
        try
        {
            var key = UserDataKeys.Hash(issuer, uid);
            var items = await store.QueryAsync<Document<UserInvitation>>(query => query.Where(item =>
                item.Type == "invite" && item.ApplicantKey == key), ct);
            return items.Select(item => Materialize(item, track: false)).ToList();
        }
        catch (CosmosException ex)
        {
            throw new StoreUnavailableException(ex);
        }
    }

    internal override async Task<int> CountAsync<T>(Expression<Func<T, bool>> match, CancellationToken ct)
    {
        try
        {
            return await store.CountAsync(Filter(match), ct);
        }
        catch (CosmosException ex)
        {
            throw new StoreUnavailableException(ex);
        }
    }

    private static Func<IQueryable<Document<T>>, IQueryable<Document<T>>> Filter<T>(Expression<Func<T, bool>> match)
    {
        var type = UserDataKeys.TypeOf(typeof(T));
        var doc = Expression.Parameter(typeof(Document<T>), "d");
        var body = new BindEntity(match.Parameters[0], Expression.Property(doc, nameof(Document<T>.Value)))
            .Visit(match.Body);
        var predicate = Expression.Lambda<Func<Document<T>, bool>>(body, doc);
        return query => query.Where(d => d.Type == type).Where(predicate);
    }

    private static Expression BindOrdering<T>(Expression expression, Expression source)
    {
        if (expression is ConstantExpression)
            return source;
        if (expression is not MethodCallExpression call || call.Method.DeclaringType != typeof(Queryable) ||
            call.Method.Name is not ("OrderBy" or "OrderByDescending" or "ThenBy" or "ThenByDescending" or "Skip" or "Take"))
            throw new InvalidOperationException("業務一覧では並べ替えとページングだけを指定できます。");

        var input = BindOrdering<T>(call.Arguments[0], source);
        var method = call.Method.GetGenericMethodDefinition().MakeGenericMethod(
            [typeof(Document<T>), .. call.Method.GetGenericArguments().Skip(1)]);
        var argument = call.Arguments[1];
        if (argument is UnaryExpression { Operand: LambdaExpression selector })
        {
            var doc = Expression.Parameter(typeof(Document<T>), "d");
            var projected = new BindEntity(selector.Parameters[0], Expression.Property(doc, nameof(Document<T>.Value)))
                .Visit(selector.Body);
            argument = Expression.Quote(Expression.Lambda(projected, doc));
        }
        return Expression.Call(method, input, argument);
    }

    internal override void Add<T>(T item)
    {
        switch (item)
        {
            case User { UserId: var id } u when id == Guid.Empty: u.UserId = Guid.NewGuid(); break;
            case UserInvitation { Id: var id } i when id == Guid.Empty: i.Id = Guid.NewGuid(); break;
            case UserAuditLog { Id: var id } a when id == Guid.Empty: a.Id = Guid.NewGuid(); break;
        }
        if (!entries.TryAdd(UserDataKeys.Id(item), new Entry(item, null, null, [])))
            throw new DbUpdateConcurrencyException("同じ業務項目が既に存在します。");
    }

    internal override void Update<T>(T item)
    {
        if (!entries.TryGetValue(UserDataKeys.Id(item), out var entry) || !ReferenceEquals(entry.Value, item))
            throw new InvalidOperationException("業務項目を読み取ってから更新してください。");
    }

    internal void ReplaceTracked<T>(T item) where T : class =>
        entries[UserDataKeys.Id(item)].Value = item;

    internal override void Remove<T>(T item)
    {
        Update(item);
        entries[UserDataKeys.Id(item)].Removed = true;
    }

    internal override void Detach<T>(T item) => entries.Remove(UserDataKeys.Id(item));
    internal override void Clear() => entries.Clear();

    internal override async Task<Transaction> BeginAsync(CancellationToken ct, IsolationLevel isolation = IsolationLevel.Unspecified)
    {
        if (transaction is not null)
            throw new InvalidOperationException("業務トランザクションを入れ子にできません。");
        transaction = await ReadGuardAsync(ct);
        return new CosmosTransaction(this);
    }

    internal override Task LockAsync(string resource, CancellationToken ct, bool shared)
    {
        if (!InTransaction)
            throw new InvalidOperationException("排他が必要な処理には業務トランザクションが必要です。");
        ct.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    internal override async Task<DateTime> UtcNowAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!store.UseServerDeadlines)
            return clock.GetUtcNow().UtcDateTime;
        try
        {
            return await store.GetUtcNowAsync(ct);
        }
        catch (CosmosException ex)
        {
            throw new StoreUnavailableException(ex);
        }
    }

    internal override void RequireBefore(DateTime? deadline)
    {
        if (deadline is { } time && (validUntil is null || time < validUntil))
            validUntil = time;
    }

    internal override async Task<T> ReadConsistentAsync<T>(Func<Task<T>> read, CancellationToken ct)
    {
        if (InTransaction)
            return await read();

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var start = await ReadGuardAsync(ct);
            T result;
            try
            {
                result = await read();
            }
            catch (StoreUnavailableException) when (!ct.IsCancellationRequested)
            {
                if (start == await ReadGuardAsync(ct))
                    throw;
                continue;
            }
            if (start == await ReadGuardAsync(ct))
                return result;
        }

        throw new StoreUnavailableException();
    }

    internal override async Task SaveChangesAsync(CancellationToken ct)
    {
        if (!InTransaction)
            await CommitAsync(null, ct);
    }

    private async Task CommitAsync(GuardSnapshot? guard, CancellationToken ct)
    {
        var changed = entries.Where(pair => pair.Value.Removed ||
            pair.Value.Original != Serialize(pair.Value.Value)).ToArray();
        if (changed.Length == 0)
        {
            if (InTransaction && guard != await ReadGuardAsync(ct))
                throw new CosmosGuardConflictException();
            return;
        }

        List<CosmosMutation> mutations = [];
        // 閲覧監査の独立した追記は、業務状態や操作受付を変更しない。
        var auditOnly = guard is null && changed.All(pair => pair.Value is
            { Removed: false, Original: null, Value: UserAuditLog { IsOperationReceipt: false } });
        if (!auditOnly)
        {
            guard ??= await ReadGuardAsync(ct);
            var next = Wrap(UserDataKeys.Guard, "guard", Guid.NewGuid());
            mutations.Add(new(guard.ETag is null ? "create" : "replace", next.Id, next, guard.ETag));
        }

        var oldKeys = changed.SelectMany(pair => pair.Value.Reservations
            .Select(key => (key, pair.Key))).ToDictionary(pair => pair.key.Id);
        var newKeys = changed.Where(pair => !pair.Value.Removed)
            .SelectMany(pair => UserDataKeys.Reservations(pair.Value.Value).Select(key => (key, pair.Key))).ToArray();
        if (newKeys.Select(pair => pair.key.Id).Distinct(StringComparer.Ordinal).Count() != newKeys.Length)
            throw new DbUpdateConcurrencyException("一意キーが競合しました。");
        var newKeyIds = newKeys.Select(pair => pair.key.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var (id, _) in oldKeys)
        {
            if (!newKeyIds.Contains(id))
                mutations.Add(new("delete", id));
        }

        foreach (var (key, target) in newKeys)
        {
            if (oldKeys.TryGetValue(key.Id, out var old) && old.Key == target)
                continue;
            var reservation = Wrap(key.Id, "reservation", new Reservation(key.Parts, target));
            mutations.Add(new(oldKeys.ContainsKey(key.Id) ? "replace" : "create", key.Id, reservation, Reservation: true));
        }

        var operations = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (id, entry) in changed)
        {
            if (entry.Removed)
            {
                if (entry.ETag is not null)
                    mutations.Add(new("delete", id, ETag: entry.ETag));
                continue;
            }

            operations.Add(id, mutations.Count);
            var document = Wrap(id, UserDataKeys.TypeOf(entry.Value.GetType()), entry.Value);
            mutations.Add(new(entry.ETag is null ? "create" : "replace", id, document, entry.ETag));
        }

        if (mutations.Count > 100)
            throw new InvalidOperationException("業務トランザクションの項目数が上限を超えました。");

        var versions = await ExecuteMutationsAsync(mutations, ct);
        foreach (var (id, entry) in changed)
        {
            if (entry.Removed)
            {
                entries.Remove(id);
                continue;
            }
            entry.ETag = versions[operations[id]];
            ApplyVersion(entry.Value, entry.ETag);
            entry.Original = Serialize(entry.Value);
            entry.Reservations = UserDataKeys.Reservations(entry.Value).ToArray();
        }
    }

    private async Task<IReadOnlyList<string?>> ExecuteMutationsAsync(IReadOnlyList<CosmosMutation> mutations, CancellationToken ct)
    {
        try
        {
            if (validUntil is { } deadline)
            {
                if (store.UseServerDeadlines)
                    return await store.ExecuteBeforeAsync(deadline, mutations, ct);
                if (clock.GetUtcNow().UtcDateTime >= deadline)
                    throw new DbUpdateConcurrencyException("業務処理の期限を過ぎました。");
            }
            var batch = store.CreateBatch();
            foreach (var operation in mutations)
            {
                var options = operation.ETag is { } etag ? Condition(etag) : null;
                switch (operation.Action)
                {
                    case "create": batch.CreateItem(operation.Item); break;
                    case "replace": batch.ReplaceItem(operation.Id, operation.Item, options); break;
                    case "delete": batch.DeleteItem(operation.Id, options); break;
                }
            }

            using var response = await store.ExecuteAsync(batch, ct);
            if (response.IsSuccessStatusCode)
                return response.Select(op => op.ETag).ToArray();
            if (mutations[0].Id == UserDataKeys.Guard && response.Count > 0 &&
                response[0].StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed)
                throw new CosmosGuardConflictException();
            if (response.Where((op, i) => i < mutations.Count && mutations[i].Reservation)
                    .Any(op => op.StatusCode == HttpStatusCode.Conflict))
                throw new UniqueReservationConflictException();
            if (response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed ||
                response.Any(op => op.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed))
                throw new DbUpdateConcurrencyException("業務項目の版または一意キーが競合しました。");
            throw new StoreUnavailableException();
        }
        catch (CosmosException ex) when (ex.Message.Contains("USER_MANAGER_GUARD_CONFLICT", StringComparison.Ordinal))
        {
            throw new CosmosGuardConflictException();
        }
        catch (CosmosException ex) when (ex.Message.Contains("USER_MANAGER_RESERVATION_CONFLICT", StringComparison.Ordinal))
        {
            throw new UniqueReservationConflictException();
        }
        catch (CosmosException ex) when (ex.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed ||
            ex.Message.Contains("USER_MANAGER_CONFLICT", StringComparison.Ordinal) ||
            ex.Message.Contains("USER_MANAGER_DEADLINE", StringComparison.Ordinal))
        {
            throw new DbUpdateConcurrencyException("業務項目の版、期限または一意キーが競合しました。");
        }
        catch (CosmosException ex)
        {
            throw new StoreUnavailableException(ex);
        }
    }

    private async Task<GuardSnapshot> ReadGuardAsync(CancellationToken ct)
    {
        var guard = await ReadAsync<Document<Guid>>(UserDataKeys.Guard, ct);
        if (guard is null)
        {
            await VerifyContainerAsync(ct);
            return new GuardSnapshot(null);
        }
        Validate(guard, "guard");
        return new GuardSnapshot(guard.ETag);
    }

    private async Task VerifyContainerAsync(CancellationToken ct)
    {
        try
        {
            _ = await store.QueryAsync<Document<Guid>>(q => q.Where(d => d.Id == UserDataKeys.Guard).Take(1), ct);
        }
        catch (CosmosException ex)
        {
            throw new StoreUnavailableException(ex);
        }
    }

    private async Task<T?> ReadAsync<T>(string id, CancellationToken ct)
    {
        try
        {
            return (await store.ReadAsync<T>(id, ct)).Resource;
        }
        catch (CosmosException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return default;
        }
        catch (CosmosException ex)
        {
            throw new StoreUnavailableException(ex);
        }
    }

    private T Materialize<T>(Document<T> document, bool track) where T : class
    {
        Validate(document, UserDataKeys.TypeOf(typeof(T)));
        if (document.Id != UserDataKeys.Id(document.Value))
            throw new StoreUnavailableException();
        if (track && entries.TryGetValue(document.Id, out var entry))
            return (T)entry.Value;
        ApplyVersion(document.Value, document.ETag);
        if (track)
            entries.Add(document.Id, new Entry(document.Value, document.ETag, Serialize(document.Value),
                UserDataKeys.Reservations(document.Value).ToArray()));
        return document.Value;
    }

    private static void Validate<T>(Document<T> document, string type)
    {
        if (document.SchemaVersion != 1 || document.Type != type || string.IsNullOrEmpty(document.ETag) || document.Value is null)
            throw new StoreUnavailableException();
    }

    private static void ApplyVersion(object value, string? etag)
    {
        if (string.IsNullOrEmpty(etag))
            throw new StoreUnavailableException();
        var version = Encoding.UTF8.GetBytes(etag);
        switch (value)
        {
            case User u: u.RowVersion = version; break;
            case UserInvitation i: i.RowVersion = version; break;
            case ClaimsSyncState s: s.RowVersion = version; break;
        }
    }

    private static string Serialize(object item) => JsonConvert.SerializeObject(item);
    private static TransactionalBatchItemRequestOptions Condition(string etag) => new() { IfMatchEtag = etag };
    private static Document<T> Wrap<T>(string id, string type, T value) =>
        new(id, "global", type, 1, value)
        {
            ApplicantKey = value is UserInvitation { CandidateIssuer: { } issuer, CandidateFirebaseUid: { } uid }
                ? UserDataKeys.Hash(issuer, uid) : null
        };

    private sealed record Document<T>(string Id, string Pk, string Type, int SchemaVersion, T Value)
    {
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        /// <summary>候補者の発行者と UID を照会するためのダイジェスト。</summary>
        public string? ApplicantKey { get; init; }

        [JsonProperty("_etag", NullValueHandling = NullValueHandling.Ignore)]
        /// <summary>Cosmos DB が付与した項目の版。</summary>
        public string? ETag { get; init; }
    }

    private sealed record Reservation(string[] Key, string Target);
    private sealed record GuardSnapshot(string? ETag);

    private sealed class Entry(object value, string? etag, string? original, UserDataKeys.UniqueKey[] reservations)
    {
        internal object Value { get; set; } = value;
        internal string? ETag { get; set; } = etag;
        internal string? Original { get; set; } = original;
        internal UserDataKeys.UniqueKey[] Reservations { get; set; } = reservations;
        internal bool Removed { get; set; }
    }

    private sealed class BindEntity(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }

    private sealed class CosmosTransaction(CosmosUserDataSession session) : Transaction
    {
        private bool committed;

        internal override async Task CommitAsync(CancellationToken ct)
        {
            await session.CommitAsync(session.transaction!, ct);
            committed = true;
        }

        /// <inheritdoc />
        public override ValueTask DisposeAsync()
        {
            session.transaction = null;
            session.validUntil = null;
            if (!committed)
                session.Clear();
            return ValueTask.CompletedTask;
        }
    }
}

// 既存の依存先エラー処理と同じ境界で扱い、SDK の詳細を HTTP に返さない。
internal sealed class StoreUnavailableException(Exception? inner = null)
    : DbException("Cosmos DB の業務状態を確認できませんでした。", inner);

internal sealed class CosmosGuardConflictException : DbUpdateConcurrencyException;

internal sealed class UniqueReservationConflictException : DbUpdateConcurrencyException;
