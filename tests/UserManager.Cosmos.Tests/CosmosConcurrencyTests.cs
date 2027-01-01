using System.Net;
using Microsoft.Azure.Cosmos;

namespace UserManager.Cosmos.Tests;

/// <summary>実際の SDK と Cosmos バッチで UserManager の移植に必要な競合を再現する。</summary>
public sealed class CosmosConcurrencyTests(CosmosEmulatorFixture fixture)
    : IClassFixture<CosmosEmulatorFixture>
{
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>実行者を剥奪した直後に別クライアントから最新状態を読み、旧 ETag による管理操作を拒否する。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RevocationInvalidatesCurrentAuthorizationAndStaleAdminBatch(bool suspend)
    {
        var (id, store) = await fixture.CreateStoreAsync(Ct);
        using var observer = fixture.CreateClient();
        var other = fixture.GetStore(observer, id);
        await SeedAsync(store, new Row("actor", "Active"), new Row("binding", "Bound"),
            new Row("target", "Active"), new Row("claims", "Synced"));

        var staleActor = await other.ReadAsync<Row>("actor", Ct);
        var staleBinding = await other.ReadAsync<Row>("binding", Ct);
        var target = await other.ReadAsync<Row>("target", Ct);
        var claims = await other.ReadAsync<Row>("claims", Ct);
        Assert.True(AllowsCurrent(staleActor, staleBinding, claims, 1));

        var revocation = store.CreateBatch();
        if (suspend)
            revocation.ReplaceItem("actor", staleActor.Resource with { State = "Suspended" }, Match(staleActor));
        else
            revocation.ReplaceItem("binding", staleBinding.Resource with { State = "Revoked" }, Match(staleBinding));
        using var revoke = await store.ExecuteAsync(revocation, Ct);
        Assert.True(revoke.IsSuccessStatusCode);
        using var attempt = await other.ExecuteAsync(other.CreateBatch()
            .CreateItem(new Row("audit", "Committed"))
            .ReplaceItem("target", target.Resource with { State = "Suspended" }, Match(target))
            .ReplaceItem("actor", staleActor.Resource, Match(staleActor))
            .ReplaceItem("binding", staleBinding.Resource, Match(staleBinding)), Ct);
        AssertRejected(attempt, HttpStatusCode.PreconditionFailed);
        Assert.Equal("Active", (await other.ReadAsync<Row>("target", Ct)).Resource.State);
        await AssertMissingAsync(other, "audit");
        Assert.False(AllowsCurrent(await other.ReadAsync<Row>("actor", Ct),
            await other.ReadAsync<Row>("binding", Ct), await other.ReadAsync<Row>("claims", Ct), 1));
    }

    /// <summary>双方が管理者二人の状態を読んだ後に書き込んでも、管理者集合のガードが二重降格を防ぐ。</summary>
    [Fact]
    public async Task ConcurrentDemotionsKeepOneActiveAdministrator()
    {
        var (id, store) = await fixture.CreateStoreAsync(Ct);
        using var observer = fixture.CreateClient();
        var other = fixture.GetStore(observer, id);
        await SeedAsync(store, new Row("admin-set", "Active", 2),
            new Row("admin-a", "Admin"), new Row("admin-b", "Admin"));

        var firstGuard = await store.ReadAsync<Row>("admin-set", Ct);
        var secondGuard = await other.ReadAsync<Row>("admin-set", Ct);
        Assert.Equal(2, firstGuard.Resource.Generation);
        Assert.Equal(firstGuard.ETag, secondGuard.ETag);
        var firstAdmin = await store.ReadAsync<Row>("admin-a", Ct);
        var secondAdmin = await other.ReadAsync<Row>("admin-b", Ct);

        var results = await Task.WhenAll(store.ExecuteAsync(Demote(store, firstAdmin, firstGuard), Ct),
            other.ExecuteAsync(Demote(other, secondAdmin, secondGuard), Ct));
        using var first = results[0];
        using var second = results[1];
        Assert.Single(results, result => result.IsSuccessStatusCode);
        AssertRejected(first.IsSuccessStatusCode ? second : first, HttpStatusCode.PreconditionFailed);
        Assert.Equal(first.IsSuccessStatusCode ? "Reader" : "Admin",
            (await other.ReadAsync<Row>("admin-a", Ct)).Resource.State);
        Assert.Equal(second.IsSuccessStatusCode ? "Reader" : "Admin",
            (await other.ReadAsync<Row>("admin-b", Ct)).Resource.State);
        Assert.Equal(1, (await other.ReadAsync<Row>("admin-set", Ct)).Resource.Generation);

        static TransactionalBatch Demote(CosmosStateStore store, ItemResponse<Row> admin, ItemResponse<Row> guard) =>
            store.CreateBatch()
                .ReplaceItem(admin.Resource.Id, admin.Resource with { State = "Reader" }, Match(admin))
                .ReplaceItem("admin-set", guard.Resource with { Generation = 1 }, Match(guard));
    }

    /// <summary>同じ招待の消費と別招待による同一 UID の予約をそれぞれ競合させ、敗者の変更を全て取り消す。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompetingAcceptancesLeaveOnlyOneUserAndReceipt(bool sameInvitation)
    {
        var (id, store) = await fixture.CreateStoreAsync(Ct);
        using var observer = fixture.CreateClient();
        var other = fixture.GetStore(observer, id);
        await SeedAsync(store, new Row("invite-a", "Open"), new Row("invite-b", "Open"));

        var firstInvite = await store.ReadAsync<Row>("invite-a", Ct);
        var secondInvite = await other.ReadAsync<Row>(sameInvitation ? "invite-a" : "invite-b", Ct);

        // 同一招待では ETag、別招待の同一 UID では予約項目の Create が競合する。
        var results = await Task.WhenAll(store.ExecuteAsync(Accept(store, firstInvite, "a", "uid-a"), Ct),
            other.ExecuteAsync(Accept(other, secondInvite, "b", sameInvitation ? "uid-b" : "uid-a"), Ct));
        using var first = results[0];
        using var second = results[1];
        Assert.Single(results, result => result.IsSuccessStatusCode);
        AssertRejected(first.IsSuccessStatusCode ? second : first,
            sameInvitation ? HttpStatusCode.PreconditionFailed : HttpStatusCode.Conflict);
        var winner = first.IsSuccessStatusCode ? "a" : "b";
        var loser = first.IsSuccessStatusCode ? "b" : "a";
        var winningInvite = sameInvitation ? "invite-a" : $"invite-{winner}";
        var otherInvite = winningInvite == "invite-a" ? "invite-b" : "invite-a";
        var winningUid = sameInvitation ? $"uid-{winner}" : "uid-a";
        Assert.Equal("Accepted", (await other.ReadAsync<Row>(winningInvite, Ct)).Resource.State);
        Assert.Equal("Open", (await other.ReadAsync<Row>(otherInvite, Ct)).Resource.State);
        Assert.Equal(winner, (await other.ReadAsync<Row>(winningUid, Ct)).Resource.State);
        Assert.Equal("Accepted", (await other.ReadAsync<Row>($"receipt-{winner}", Ct)).Resource.State);
        await AssertMissingAsync(other, $"user-{loser}");
        await AssertMissingAsync(other, $"receipt-{loser}");
        if (sameInvitation)
            await AssertMissingAsync(other, $"uid-{loser}");

        static TransactionalBatch Accept(CosmosStateStore store, ItemResponse<Row> invite, string user, string uid) =>
            store.CreateBatch()
                .CreateItem(new Row($"user-{user}", "PendingActivation"))
                .CreateItem(new Row($"receipt-{user}", "Accepted"))
                .CreateItem(new Row(uid, user))
                .ReplaceItem(invite.Resource.Id, invite.Resource with { State = "Accepted" }, Match(invite));
    }

    /// <summary>Firebase の応答が遅延または成功後に停止しても、期限だけで新ワーカーに所有権を渡さない。</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClaimsOwnerBlocksOtherWorkersUntilExternalRequestTerminates(bool stopsAfterFirebase)
    {
        var (id, store) = await fixture.CreateStoreAsync(Ct);
        using var observer = fixture.CreateClient();
        var other = fixture.GetStore(observer, id);
        await SeedAsync(store, new Row("actor", "Active"), new Row("binding", "Bound"),
            new Row("claims", "Pending"));

        var oldClaims = await store.ReadAsync<Row>("claims", Ct);
        using var acquired = await store.ExecuteAsync(store.CreateBatch()
            .CreateItem(new Row("uid-lock", "old", Heartbeat: DateTimeOffset.UnixEpoch)), Ct);
        Assert.True(acquired.IsSuccessStatusCode);
        var oldLock = await store.ReadAsync<Row>("uid-lock", Ct);
        Assert.True(oldLock.Resource.Heartbeat < DateTimeOffset.UnixEpoch.AddMinutes(5));

        // 応答の終端をテスト側で制御し、実 Firebase の終端確認とは別に扱う。
        var firebase = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.False(firebase.Task.IsCompleted);
        await AssertLockConflictAsync();
        using var newer = await other.ExecuteAsync(other.CreateBatch()
            .ReplaceItem("claims", oldClaims.Resource with { Generation = 2 }, Match(oldClaims)), Ct);
        Assert.True(newer.IsSuccessStatusCode);

        firebase.SetResult(1);
        Assert.Equal(1L, await firebase.Task);
        if (!stopsAfterFirebase)
        {
            using var stale = await store.ExecuteAsync(store.CreateBatch()
                .DeleteItem("uid-lock", Match(oldLock))
                .ReplaceItem("claims", oldClaims.Resource with { State = "Synced" }, Match(oldClaims)), Ct);
            AssertRejected(stale, HttpStatusCode.PreconditionFailed);
        }

        // 旧ワーカーの停止または旧世代の確定失敗後も、明示的な復旧まではロックを保持する。
        await AssertLockConflictAsync();
        var pending = await other.ReadAsync<Row>("claims", Ct);
        Assert.Equal(2, pending.Resource.Generation);
        Assert.False(AllowsCurrent(await other.ReadAsync<Row>("actor", Ct),
            await other.ReadAsync<Row>("binding", Ct), pending, 1));

        // 外部要求の終端を確認した運用操作を模擬し、最新世代で修復する。
        using var recovered = await other.ExecuteAsync(other.CreateBatch()
            .ReplaceItem("uid-lock", new Row("uid-lock", "new", 2), Match(oldLock)), Ct);
        Assert.True(recovered.IsSuccessStatusCode);
        var newLock = await other.ReadAsync<Row>("uid-lock", Ct);
        using var delayed = await store.ExecuteAsync(store.CreateBatch().DeleteItem("uid-lock", Match(oldLock)), Ct);
        AssertRejected(delayed, HttpStatusCode.PreconditionFailed);
        using var synced = await other.ExecuteAsync(other.CreateBatch()
            .ReplaceItem("claims", pending.Resource with { State = "Synced" }, Match(pending))
            .DeleteItem("uid-lock", Match(newLock)), Ct);
        Assert.True(synced.IsSuccessStatusCode);
        var repaired = await store.ReadAsync<Row>("claims", Ct);
        Assert.Equal(2, repaired.Resource.Generation);
        var actor = await store.ReadAsync<Row>("actor", Ct);
        var binding = await store.ReadAsync<Row>("binding", Ct);
        Assert.False(AllowsCurrent(actor, binding, repaired, 1));
        Assert.True(AllowsCurrent(actor, binding, repaired, 2));
        await AssertMissingAsync(store, "uid-lock");

        async Task AssertLockConflictAsync()
        {
            using var competing = await other.ExecuteAsync(other.CreateBatch()
                .CreateItem(new Row("uid-lock", "new", 2)), Ct);
            AssertRejected(competing, HttpStatusCode.Conflict);
        }
    }

    private static bool AllowsCurrent(ItemResponse<Row> actor, ItemResponse<Row> binding, ItemResponse<Row> claims, int version) =>
        actor.Resource.State == "Active" && binding.Resource.State == "Bound" &&
        claims.Resource.State == "Synced" && claims.Resource.Generation == version;

    private static TransactionalBatchItemRequestOptions Match(ItemResponse<Row> row) => new() { IfMatchEtag = row.ETag };

    private static void AssertRejected(TransactionalBatchResponse response, HttpStatusCode expected)
    {
        Assert.False(response.IsSuccessStatusCode);
        Assert.Contains(response, operation => operation.StatusCode == expected);
    }

    private async Task SeedAsync(CosmosStateStore store, params Row[] rows)
    {
        var batch = store.CreateBatch();
        foreach (var row in rows)
            batch.CreateItem(row);
        using var result = await store.ExecuteAsync(batch, Ct);
        Assert.True(result.IsSuccessStatusCode, $"シード失敗 ({result.StatusCode})");
    }

    private async Task AssertMissingAsync(CosmosStateStore store, string id)
    {
        var error = await Assert.ThrowsAsync<CosmosException>(() => store.ReadAsync<Row>(id, Ct));
        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
    }

    private sealed record Row(string Id, string State, int Generation = 1, DateTimeOffset? Heartbeat = null)
    {
        /// <summary>テストデータを同じ論理パーティションに格納する固定キー。</summary>
        public string Pk => "global";
    }
}
