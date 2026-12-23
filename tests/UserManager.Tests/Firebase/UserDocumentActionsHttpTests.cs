using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Services;
using UserManager.API.Cli;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;
using ApiHost = UserManager.Tests.Firebase.AdminUsersHttpTests.ApiHost;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

/// <summary>登録済み本人の文書操作の受付を HTTP 経由で検証する。</summary>
[Collection("Firebase Admin environment")]
public sealed class UserDocumentActionsHttpTests
{
    private const string Route = "/api/v1/users/me/document-actions";
    private static readonly DocumentActionSubmissionDto Terms = new("Terms", 1, "Agree", true);
    private static readonly DocumentActionSubmissionDto Privacy = new("Privacy", 1, "Acknowledge", true);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>未認証の要求は拒否し、応答を保存しない。</summary>
    [Fact]
    public async Task AnonymousRequestIsRejectedWithoutCaching()
    {
        await using var host = new ApiHost(null);
        using var client = CreateClient(host);
        await AssertOutcomeAsync(client, [Terms, Privacy], HttpStatusCode.Unauthorized);
    }

    /// <summary>アプリクレームやクエリで本人を差し替えられず、同時送信と再送でも初回日時を返す。</summary>
    [SqlServerFact]
    public async Task SqlServerRecordsForBoundUserAndReplaysOriginalResult()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var actor = await host.SeedAsync(db, "document-actor", AppRoles.Writer);
        var other = await host.SeedAsync(db, "document-other");
        var sync = await db.ClaimsSyncStates.SingleAsync(state => state.UserId == actor.Id, Ct);
        sync.DesiredVersion = 3;
        sync.Status = ClaimsSyncStatuses.Pending;
        await SeedVersionsAsync(db);
        var user = await db.Users.AsNoTracking().SingleAsync(user => user.UserId == actor.Id, Ct);

        using var client = CreateClient(host, host.SignToken(actor with { Id = other.Id }, AppRoles.Admin, version: 1));
        using var retryClient = CreateClient(host, host.SignInWithoutAppClaims(actor.Uid));
        var clock = db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]");
        var start = await clock.SingleAsync(Ct);
        var a = SendAsync(client, [Privacy, Terms], $"{Route}?userId={other.Id}&uid={other.Uid}");
        var b = SendAsync(retryClient, [Terms, Privacy]);
        await Task.WhenAll(a, b);
        using var response = await a;
        using var concurrent = await b;
        var first = await ReadSuccessAsync(response);
        Assert.Equal(first, await ReadSuccessAsync(concurrent));
        var end = await clock.SingleAsync(Ct);
        Assert.Collection(first,
            terms => Assert.Equal(("Terms", 1, "Agree"), (terms.Kind, terms.Version, terms.Action)),
            privacy => Assert.Equal(("Privacy", 1, "Acknowledge"), (privacy.Kind, privacy.Version, privacy.Action)));
        Assert.All(first, operation =>
        {
            Assert.InRange(operation.ActedAt, start, end);
            Assert.Equal(DateTimeKind.Utc, operation.ActedAt.Kind);
        });

        using var retry = await SendAsync(retryClient, [Terms, Privacy]);
        Assert.Equal(first, await ReadSuccessAsync(retry));

        var saved = await db.DocumentActions.AsNoTracking().OrderByDescending(action => action.Kind).ToListAsync(Ct);
        Assert.Equal(first, saved.Select(action => new RecordedDocumentActionDto(
            action.Kind, action.Version, action.Action, action.ActedAt)).ToArray());
        Assert.All(saved, action => Assert.Equal((actor.Id, "Reconfirmation"), (action.UserId, action.Source)));
        var after = await db.Users.AsNoTracking().SingleAsync(user => user.UserId == actor.Id, Ct);
        Assert.Equal(user.RowVersion, after.RowVersion);
        var syncAfter = await db.ClaimsSyncStates.AsNoTracking().SingleAsync(state => state.UserId == actor.Id, Ct);
        Assert.Equal(sync.RowVersion, syncAfter.RowVersion);
        Assert.Empty(host.Writes);
    }

    /// <summary>停止中・未登録・紐付け失効済みの利用者と、再認証が必要なセッションは記録できない。</summary>
    [SqlServerFact]
    public async Task SqlServerRejectsInactiveUnboundAndStaleSessions()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var actor = await host.SeedAsync(db, "document-suspended", AppRoles.User);
        var user = await db.Users.SingleAsync(user => user.UserId == actor.Id, Ct);
        user.Status = UserStatuses.Suspended;
        await SeedVersionsAsync(db);

        using var client = CreateClient(host, actor.Token);
        await AssertOutcomeAsync(client, [Terms, Privacy], HttpStatusCode.Forbidden);
        user.Status = UserStatuses.Active;
        user.SessionValidAfter = DateTime.UtcNow;
        await db.SaveChangesAsync(Ct);
        var oldAuthTime = DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeSeconds();
        client.DefaultRequestHeaders.Authorization = new("Bearer", host.SignToken(actor, AppRoles.User, 2, oldAuthTime));
        await AssertOutcomeAsync(client, [Terms, Privacy], HttpStatusCode.Unauthorized);

        var binding = await db.UserIdentities.SingleAsync(identity => identity.UserId == actor.Id, Ct);
        binding.RevokedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(Ct);
        await AssertOutcomeAsync(client, [Terms, Privacy], HttpStatusCode.NotFound);
        client.DefaultRequestHeaders.Authorization = new("Bearer", host.SignInWithoutAppClaims("unknown-document-user"));
        await AssertOutcomeAsync(client, [Terms, Privacy], HttpStatusCode.NotFound);
        Assert.Empty(await db.DocumentActions.ToListAsync(Ct));
        Assert.Empty(host.Writes);
    }

    /// <summary>不正入力や古い版を拒否し、履歴を残さない。</summary>
    [SqlServerFact]
    public async Task SqlServerRejectsInvalidActionsAndVersionConflict()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var actor = await host.SeedAsync(db, "document-validation", AppRoles.User);
        await SeedVersionsAsync(db);
        db.DocumentVersions.Add(Version("Terms", 2));
        await db.SaveChangesAsync(Ct);

        using var client = CreateClient(host, actor.Token);
        var currentTerms = Terms with { Version = 2 };
        DocumentActionSubmissionDto?[]?[] invalid =
        [
            null, [], [null, Privacy], [currentTerms], [currentTerms, currentTerms], [currentTerms, Privacy, Privacy],
            [currentTerms, Privacy with { Confirmed = false }], [currentTerms, Privacy with { Action = "Agree" }],
            [currentTerms, Privacy with { Kind = "Unknown" }], [currentTerms, Privacy with { Version = 0 }]
        ];
        foreach (var actions in invalid)
            await AssertOutcomeAsync(client, actions, HttpStatusCode.BadRequest);

        await AssertOutcomeAsync(client, [Terms, Privacy], HttpStatusCode.Conflict);
        Assert.Empty(await db.DocumentActions.ToListAsync(Ct));
    }

    /// <summary>別端末で一部が確定している場合は 409 を返し、現時点の必要操作を再送できる。</summary>
    [SqlServerFact]
    public async Task SqlServerRejectsPartialReplayAndAcceptsRemainingAction()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var actor = await host.SeedAsync(db, "document-two-devices", AppRoles.User);
        await SeedVersionsAsync(db);
        db.InitialDocumentExemptions.Add(new InitialDocumentExemption { UserId = actor.Id, Kind = "Privacy" });
        await db.SaveChangesAsync(Ct);

        using var otherDevice = CreateClient(host, actor.Token);
        using var termsResponse = await SendAsync(otherDevice, [Terms]);
        var agreed = Assert.Single(await ReadSuccessAsync(termsResponse));
        db.DocumentVersions.Add(Version("Privacy", 2));
        await db.SaveChangesAsync(Ct);

        using var client = CreateClient(host, actor.Token);
        var currentPrivacy = Privacy with { Version = 2 };
        await AssertOutcomeAsync(client, [Terms, currentPrivacy], HttpStatusCode.Conflict);
        var unchanged = Assert.Single(await db.DocumentActions.AsNoTracking().ToListAsync(Ct));
        Assert.Equal((agreed.Kind, agreed.Version, agreed.ActedAt), (unchanged.Kind, unchanged.Version, unchanged.ActedAt));
        using var remaining = await SendAsync(client, [currentPrivacy]);
        var acknowledged = Assert.Single(await ReadSuccessAsync(remaining));
        Assert.Equal(("Privacy", 2, "Acknowledge"), (acknowledged.Kind, acknowledged.Version, acknowledged.Action));
    }

    /// <summary>同時改定と通知版の判定、別セッションでの操作、公開済みでも施行前の拒否と取消を検証する。</summary>
    [SqlServerFact]
    public async Task SqlServerRevisionScheduleAppliesIndependentlyOfAnnouncements()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var actor = await host.SeedAsync(db, "document-publication", AppRoles.User);
        using var original = CreateClient(host, actor.Token);
        using var other = CreateClient(host, host.SignInWithoutAppClaims(actor.Uid));
        var now = await db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]").SingleAsync(Ct);
        now = DateTime.SpecifyKind(now, DateTimeKind.Utc);
        await PublishAsync(Revision("Terms", 1, -8), Revision("Privacy", 1, -8));
        db.InitialDocumentExemptions.AddRange(
            new InitialDocumentExemption { UserId = actor.Id, Kind = "Terms" },
            new InitialDocumentExemption { UserId = actor.Id, Kind = "Privacy" });
        await db.SaveChangesAsync(Ct);

        await PublishAsync(Revision("Privacy", 2, -7, requiresAction: false));
        await AssertRequiredAsync();
        await PublishAsync(Revision("Terms", 2, -6));
        await AssertRequiredAsync(new RequiredDocumentActionDto("Terms", 2, "Agree"));
        await PublishAsync(Revision("Terms", 3, -5), Revision("Privacy", 3, -5));
        await AssertRequiredAsync(new("Terms", 3, "Agree"), new("Privacy", 3, "Acknowledge"));
        await PublishAsync(Revision("Privacy", 4, -4, requiresAction: false));
        await AssertRequiredAsync(new("Terms", 3, "Agree"), new("Privacy", 4, "Acknowledge"));
        await AssertOutcomeAsync(original, [Terms with { Version = 3 }, Privacy with { Version = 3 }], HttpStatusCode.Conflict);
        Assert.Empty(await db.DocumentActions.ToListAsync(Ct));

        using var confirmed = await SendAsync(other, [Terms with { Version = 3 }, Privacy with { Version = 4 }]);
        Assert.Equal(2, (await ReadSuccessAsync(confirmed)).Length);
        await AssertRequiredAsync();

        await PublishAsync(Revision("Terms", 4, 1));
        using var published = await original.GetAsync("/api/v1/documents/Terms/versions/4", Ct);
        Assert.Equal(HttpStatusCode.OK, published.StatusCode);
        Assert.Equal(now.AddDays(1), (await AssertRequiredAsync()).NextEffectiveAt);
        await AssertOutcomeAsync(original, [Terms with { Version = 4 }], HttpStatusCode.Conflict);
        Assert.True(await CancelDocumentCommand.CancelAsync(db, "Terms", 4, Ct));
        using var cancelled = await original.GetAsync("/api/v1/documents/Terms/versions/4", Ct);
        var cancelledVersion = Assert.IsType<DocumentVersionDto>(
            await cancelled.Content.ReadFromJsonAsync<DocumentVersionDto>(Ct));
        Assert.NotNull(cancelledVersion.CancelledAt);
        Assert.Null((await AssertRequiredAsync()).NextEffectiveAt);
        Assert.Equal(2, await db.DocumentActions.CountAsync(Ct));

        DocumentVersion Revision(string kind, int version, int effectiveOffset, bool requiresAction = true) => new()
        {
            Kind = kind, Version = version, Body = "検証用本文", Changes = "変更点",
            PublishedAt = now.AddDays(-9), EffectiveAt = now.AddDays(effectiveOffset), RequiresAction = requiresAction
        };

        async Task PublishAsync(params DocumentVersion[] editions)
        {
            foreach (var edition in editions)
                await RegisterDocumentCommand.InsertAsync(db, edition, Ct);
        }

        async Task<UserDocumentStatusDto> AssertRequiredAsync(params RequiredDocumentActionDto[] expected)
        {
            using var response = await original.GetAsync("/api/v1/users/me/documents", Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var status = Assert.IsType<UserDocumentStatusDto>(
                await response.Content.ReadFromJsonAsync<UserDocumentStatusDto>(Ct));
            Assert.Equal(expected, status.RequiredActions.ToArray());
            return status;
        }
    }

    /// <summary>現行版の欠落や片方の保存失敗時に 503 を返し、履歴を残さない。</summary>
    [SqlServerFact]
    public async Task SqlServerSaveFailureReturnsUnavailableWithoutPartialHistory()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var actor = await host.SeedAsync(db, "document-save-failure", AppRoles.User);
        db.DocumentVersions.Add(Version("Terms", 1));
        await db.SaveChangesAsync(Ct);
        using var client = CreateClient(host, actor.Token);
        await AssertOutcomeAsync(client, [Terms, Privacy], HttpStatusCode.ServiceUnavailable);

        db.DocumentVersions.Add(Version("Privacy", 1));
        await db.SaveChangesAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE [DocumentActions] ADD CONSTRAINT [CK_Test_RejectPrivacy] CHECK ([Kind] <> N'Privacy');
            """, Ct);
        await AssertOutcomeAsync(client, [Terms, Privacy], HttpStatusCode.ServiceUnavailable);
        Assert.Empty(await db.DocumentActions.ToListAsync(Ct));
        Assert.Empty(host.Writes);
    }

    private static HttpClient CreateClient(ApiHost host, string? token = null)
    {
        var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        if (token is not null)
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return client;
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, IReadOnlyList<DocumentActionSubmissionDto?>? actions,
        string route = Route) => client.PostAsJsonAsync(route, new DocumentActionsRequestDto(actions), Ct);

    private static async Task AssertOutcomeAsync(HttpClient client, IReadOnlyList<DocumentActionSubmissionDto?>? actions,
        HttpStatusCode expected)
    {
        using var response = await SendAsync(client, actions);
        Assert.Equal(expected, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    private static async Task<RecordedDocumentActionDto[]> ReadSuccessAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var result = Assert.IsType<DocumentActionsResponseDto>(await response.Content.ReadFromJsonAsync<DocumentActionsResponseDto>(Ct));
        return result.Actions.ToArray();
    }

    private static async Task SeedVersionsAsync(UserDbContext db)
    {
        db.DocumentVersions.AddRange(Version("Terms", 1), Version("Privacy", 1));
        await db.SaveChangesAsync(Ct);
    }

    private static DocumentVersion Version(string kind, int version)
    {
        var date = DateTime.UtcNow.Date.AddDays(version - 3);
        return new DocumentVersion
        {
            Kind = kind, Version = version, Body = "本文", Changes = "変更点", RequiresAction = true,
            PublishedAt = date, EffectiveAt = date
        };
    }
}
