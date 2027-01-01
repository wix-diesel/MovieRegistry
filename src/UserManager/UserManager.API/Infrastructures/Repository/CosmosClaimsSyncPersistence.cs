using System.Net;
using Microsoft.Azure.Cosmos;
using Microsoft.EntityFrameworkCore;
using UserManager.Cosmos;

namespace UserManager.API.Infrastructures.Repository;

internal sealed class CosmosClaimsSyncPersistence(CosmosStateStore store, TimeProvider clock) : IClaimsSyncPersistence
{
    /// <inheritdoc />
    public IClaimsSyncSession CreateSession() => new Session(store, clock);

    private sealed class Session(CosmosStateStore store, TimeProvider clock) : IClaimsSyncSession
    {
        private Lease? lease;
        private string? etag;
        private bool inFlight;

        /// <inheritdoc />
        public Task OpenAsync(CancellationToken ct) => Task.CompletedTask;

        /// <inheritdoc />
        public Task<ClaimsSyncTarget?> ReadAsync(Guid userId, CancellationToken ct)
        {
            var db = new CosmosUserDataSession(store, clock);
            return db.ReadConsistentAsync(async () =>
            {
                var user = await db.UserAsync(userId, ct, track: false);
                var state = await db.ClaimsAsync(userId, ct, track: false);
                if (user is null || state is null)
                    return null;
                var identity = await CosmosIdentityRepository.FindForUserAsync(db, userId, ct);
                var resume = user.Status == UserStatuses.PendingActivation &&
                    await ClaimsSyncPersistence.HasResumeReceiptAsync(db, userId, state.DesiredVersion, ct);
                return new ClaimsSyncTarget(state, user, identity, resume);
            }, ct);
        }

        /// <inheritdoc />
        public async Task<bool> TryLockAsync(string issuer, string uid, CancellationToken ct)
        {
            var id = $"claims-lock:{UserDataKeys.Hash(issuer, uid)}";
            var candidate = new Lease(id, "global", "claims-lock", 1, Guid.NewGuid(), clock.GetUtcNow(), false, null);
            try
            {
                using var response = await store.ExecuteAsync(store.CreateBatch().CreateItem(candidate), ct);
                if (response.StatusCode == HttpStatusCode.Conflict || response.Any(op => op.StatusCode == HttpStatusCode.Conflict))
                    return false;
                EnsureSuccess(response);
                lease = candidate;
                etag = response[0].ETag;
                return true;
            }
            catch (CosmosException ex)
            {
                throw new StoreUnavailableException(ex);
            }
        }

        /// <inheritdoc />
        public async Task<bool> SaveAsync(ClaimsSyncTarget target, CancellationToken ct)
        {
            var db = new CosmosUserDataSession(store, clock);
            var id = target.User.UserId;
            try
            {
                await using var transaction = await db.BeginAsync(ct);
                var user = await db.UserAsync(id, ct);
                var state = await db.ClaimsAsync(id, ct);
                var identity = await CosmosIdentityRepository.FindForUserAsync(db, id, ct);
                if (user is null || state is null || state.DesiredVersion != target.State.DesiredVersion ||
                    !user.RowVersion.AsSpan().SequenceEqual(target.User.RowVersion) ||
                    !state.RowVersion.AsSpan().SequenceEqual(target.State.RowVersion) ||
                    identity?.Id != target.Identity?.Id)
                    return false;

                db.ReplaceTracked(target.State);
                if (target.ResumeRequested && target.State.Status == ClaimsSyncStatuses.Synced)
                    user.Status = UserStatuses.Active;
                await transaction.CommitAsync(ct);
                return true;
            }
            catch (DbUpdateConcurrencyException)
            {
                return false;
            }
        }

        /// <inheritdoc />
        public async Task BeginFirebaseWriteAsync(long? version, CancellationToken ct)
        {
            // 更新が未確定の場合も排他を保持する。時刻やリース期限で横取りしない。
            inFlight = true;
            await SetInFlightAsync(true, version, ct);
        }

        /// <inheritdoc />
        public async Task EndFirebaseWriteAsync(CancellationToken ct)
        {
            await SetInFlightAsync(false, null, ct);
            inFlight = false;
        }

        private async Task SetInFlightAsync(bool writing, long? version, CancellationToken ct)
        {
            var candidate = lease! with { InFlight = writing, InFlightVersion = version, HeartbeatAt = clock.GetUtcNow() };
            try
            {
                using var response = await store.ExecuteAsync(store.CreateBatch()
                    .ReplaceItem(candidate.Id, candidate, new TransactionalBatchItemRequestOptions { IfMatchEtag = etag }), ct);
                EnsureSuccess(response);
                lease = candidate;
                etag = response[0].ETag;
            }
            catch (CosmosException ex)
            {
                throw new StoreUnavailableException(ex);
            }
        }

        /// <summary>Firebase 更新が未確定の状態を除き、所有中の UID 排他を解放する。</summary>
        public async ValueTask DisposeAsync()
        {
            if (lease is null || inFlight)
                return;
            try
            {
                using var response = await store.ExecuteAsync(store.CreateBatch()
                    .DeleteItem(lease.Id, new TransactionalBatchItemRequestOptions { IfMatchEtag = etag }), CancellationToken.None);
                EnsureSuccess(response);
            }
            catch (CosmosException ex)
            {
                throw new StoreUnavailableException(ex);
            }
        }

        private static void EnsureSuccess(TransactionalBatchResponse response)
        {
            if (!response.IsSuccessStatusCode || response.Count == 0)
                throw new StoreUnavailableException();
        }

        private sealed record Lease(string Id, string Pk, string Type, int SchemaVersion, Guid Owner,
            DateTimeOffset HeartbeatAt, bool InFlight, long? InFlightVersion);
    }
}
