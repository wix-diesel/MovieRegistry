using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using DotNext;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using UserManager.API;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Interfaces;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

/// <summary>実際の管理 API と SQL Server を使い、署名・業務確定・同期の境界を確認する。</summary>
[Collection("Firebase Admin environment")]
public sealed partial class AdminUsersHttpTests
{
    private const string Path = "/api/v1/admin/users";
    private const string Issuer = "https://securetoken.google.com/" + CredentialFile.Project;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>管理 SDK 無効時は旧管理経路も招待・同期経路も公開しない。</summary>
    [Fact]
    public async Task DisabledFirebaseAdminDoesNotPublishManagementRoutes()
    {
        await using var host = new ApiHost(connection: null);
        using var client = CreateClient(host);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(SyncPath(Guid.NewGuid()), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(InvitationsPath, Ct)).StatusCode);
        using var legacyCreate = await SendAsync(client, HttpMethod.Post, Path);
        Assert.Equal(HttpStatusCode.NotFound, legacyCreate.StatusCode);
    }

    /// <summary>同期障害で DB の降格を保持し、再送と手動再同期を既存 URL から確認する。</summary>
    [SqlServerFact]
    public async Task RoleChangeAndManualSyncPreserveDemotionDuringFirebaseFailure()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "admin");
        var target = await host.SeedAsync(db, "target");
        var unconfigured = await host.SeedAsync(db, "legacy", AppRoles.User, bound: false);
        using var client = CreateClient(host);

        using var anonymous = await SendAsync(client, HttpMethod.Get, Path);
        await ExpectProblemAsync(anonymous, HttpStatusCode.Unauthorized, "authentication_required");
        using var profile = await client.GetAsync("/api/v1/users/me", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, profile.StatusCode);
        Assert.Contains(profile.Headers.WwwAuthenticate, value => value.Scheme == "Bearer");
        using var legacyCreate = await SendAsync(client, HttpMethod.Post, Path, admin.Token);
        await ExpectProblemAsync(legacyCreate, HttpStatusCode.Conflict, "invitation_flow_required");
        using var deleteWithoutPreconditions = await SendAsync(client, HttpMethod.Delete, $"{Path}/{target.Id}", admin.Token);
        await ExpectProblemAsync(deleteWithoutPreconditions, HttpStatusCode.BadRequest, "invalid_idempotency_key");

        using var list = await SendAsync(client, HttpMethod.Get, Path + "?pageSize=1000", admin.Token);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.True(list.Headers.CacheControl?.NoStore);
        var page = (await list.Content.ReadFromJsonAsync<AdminUserListResponseDto>(Ct))!;
        Assert.Equal(100, page.PageSize);
        Assert.Equal(3, page.TotalItems);
        Assert.Equal("NotConfigured", page.Items.Single(user => user.UserId == unconfigured.Id).ClaimsSync?.Status);
        var etag = page.Items.Single(user => user.UserId == target.Id).ETag!;
        var rolePath = RolePath(target.Id);

        host.FailClaimsWrite = true;
        using var changed = await SendAsync(client, HttpMethod.Put, rolePath, admin.Token,
            key: "demote", etag: etag, body: new { role = AppRoles.User, reason = "Fixture" });
        Assert.Equal(HttpStatusCode.Accepted, changed.StatusCode);
        Assert.Equal(SyncPath(target.Id), changed.Headers.Location?.AbsolutePath);
        Assert.NotEqual(etag, changed.Headers.ETag?.ToString());
        var changedUser = (await changed.Content.ReadFromJsonAsync<AdminUserListItemDto>(Ct))!;
        Assert.Equal(AppRoles.User, changedUser.Role);
        Assert.Equal(UserStatuses.Active, changedUser.Status);
        Assert.Equal(3, changedUser.ClaimsSync?.DesiredVersion);
        Assert.Equal(2, changedUser.ClaimsSync?.SyncedVersion);
        Assert.Equal(ClaimsSyncStatuses.Error, changedUser.ClaimsSync?.Status);

        var stored = await db.Users.AsNoTracking().SingleAsync(user => user.UserId == target.Id, Ct);
        Assert.Equal(AppRoles.User, stored.Role);
        Assert.NotNull(stored.SessionValidAfter);
        var audit = await db.UserAuditLogs.SingleAsync(row => row.Action == UserAuditActions.RoleChange, Ct);
        Assert.Equal((admin.Id, target.Id, "demote", AppRoles.Admin, AppRoles.User),
            (audit.ActorUserId, audit.TargetUserId, audit.OperationId, audit.BeforeState, audit.AfterState));
        Assert.Equal("Fixture", audit.Detail);
        Assert.Equal(3, audit.DesiredVersion);
        Assert.True(audit.IsOperationReceipt);
        Assert.Null(audit.ActorEmail);
        Assert.Null(audit.TargetEmail);
        Assert.True(await db.UserAuditLogs.AnyAsync(row => row.Action == UserAuditActions.List, Ct));

        using var staleToken = await SendAsync(client, HttpMethod.Get, Path, target.Token);
        await ExpectProblemAsync(staleToken, HttpStatusCode.Forbidden, "admin_required");
        using var staleVersion = await SendAsync(client, HttpMethod.Put, rolePath, admin.Token,
            key: "stale", etag: etag, body: new { role = AppRoles.Writer });
        await ExpectProblemAsync(staleVersion, HttpStatusCode.PreconditionFailed, "etag_mismatch");
        using var reusedKey = await SendAsync(client, HttpMethod.Put, rolePath, admin.Token,
            key: "demote", etag: etag, body: new { role = AppRoles.Writer, reason = "Fixture" });
        await ExpectProblemAsync(reusedKey, HttpStatusCode.Conflict, "idempotency_key_reused");
        using var replay = await SendAsync(client, HttpMethod.Put, rolePath, admin.Token,
            key: "demote", etag: etag, body: new { role = AppRoles.User, reason = "Fixture" });
        Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);
        Assert.Single(host.Writes);

        var syncPath = SyncPath(target.Id);
        using var state = await SendAsync(client, HttpMethod.Get, syncPath, admin.Token);
        Assert.Equal(HttpStatusCode.OK, state.StatusCode);
        var stateJson = await state.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("email", stateJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(target.Uid, stateJson);
        var pending = (await state.Content.ReadFromJsonAsync<AdminClaimsSyncStateDto>(Ct))!;
        Assert.Equal(ClaimsSyncActions.Claims | ClaimsSyncActions.Revoke, pending.PendingActions);
        Assert.Equal("Claims_PermissionDenied", pending.LastError);
        Assert.True(await db.UserAuditLogs.AnyAsync(row => row.Action == UserAuditActions.ClaimsSyncRead, Ct));

        using var injectedBody = await SendAsync(client, HttpMethod.Post, syncPath, admin.Token,
            key: "resync", body: new { role = AppRoles.Admin, claims = new { unrelated = true } });
        await ExpectProblemAsync(injectedBody, HttpStatusCode.BadRequest, "unexpected_sync_input");
        using var injectedQuery = await SendAsync(client, HttpMethod.Post, syncPath + "?role=Admin", admin.Token, key: "resync");
        await ExpectProblemAsync(injectedQuery, HttpStatusCode.BadRequest, "unexpected_sync_input");
        Assert.Single(host.Writes);

        using var stillPending = await SendAsync(client, HttpMethod.Post, syncPath, admin.Token, key: "retry-during-outage");
        Assert.Equal(HttpStatusCode.Accepted, stillPending.StatusCode);
        Assert.Equal(syncPath, stillPending.Headers.Location?.AbsolutePath);
        var failedRetry = (await stillPending.Content.ReadFromJsonAsync<AdminClaimsSyncStateDto>(Ct))!;
        Assert.Equal(3, failedRetry.DesiredVersion);
        Assert.Equal("Claims_PermissionDenied", failedRetry.LastError);

        host.FailClaimsWrite = false;
        using var resynced = await SendAsync(client, HttpMethod.Post, syncPath, admin.Token, key: "resync");
        Assert.Equal(HttpStatusCode.OK, resynced.StatusCode);
        var synced = (await resynced.Content.ReadFromJsonAsync<AdminClaimsSyncStateDto>(Ct))!;
        Assert.Equal(ClaimsSyncStatuses.Synced, synced.Status);
        Assert.Equal(3, synced.DesiredVersion);
        Assert.Equal(3, synced.SyncedVersion);
        Assert.Null(synced.LastError);
        Assert.Equal(AppRoles.User, host.Claims[target.Uid]["role"]);
        Assert.Equal(3L, host.Claims[target.Uid]["claims_version"]);
        Assert.Equal(target.Id.ToString("D"), host.Claims[target.Uid]["app_user_id"]);
        Assert.Equal(3, host.Claims[target.Uid].Count);
        Assert.Equal(["Claims", "Claims", "Claims", "Revoke"], host.Writes.ToArray());

        using var replayResync = await SendAsync(client, HttpMethod.Post, syncPath, admin.Token, key: "resync");
        Assert.Equal(HttpStatusCode.OK, replayResync.StatusCode);
        Assert.Equal(4, host.Writes.Count);
        using var wrongTarget = await SendAsync(client, HttpMethod.Post, SyncPath(admin.Id), admin.Token, key: "resync");
        await ExpectProblemAsync(wrongTarget, HttpStatusCode.Conflict, "idempotency_key_reused");
        Assert.Equal(3, await db.UserAuditLogs.CountAsync(row => row.IsOperationReceipt, Ct));
    }

    /// <summary>自己降格を拒否し、同じロールの送信では ETag と同期版を維持する。</summary>
    [SqlServerFact]
    public async Task SelfDemotionAndInvalidInputsDoNotMutateRole()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "only-admin");
        using var client = CreateClient(host);
        var path = RolePath(admin.Id);

        using var self = await SendAsync(client, HttpMethod.Put, path, admin.Token,
            key: "self", etag: admin.ETag, body: new { role = AppRoles.Writer });
        await ExpectProblemAsync(self, HttpStatusCode.Forbidden, "self_demotion");
        using var weak = await SendAsync(client, HttpMethod.Put, path, admin.Token,
            key: "invalid", etag: "W/" + admin.ETag, body: new { role = AppRoles.Writer });
        await ExpectProblemAsync(weak, HttpStatusCode.BadRequest, "invalid_if_match");
        using var invalidBody = await SendAsync(client, HttpMethod.Put, path, admin.Token,
            key: "invalid", etag: admin.ETag, body: new { role = AppRoles.Admin, status = UserStatuses.Suspended });
        await ExpectProblemAsync(invalidBody, HttpStatusCode.BadRequest, "invalid_input");
        using var missingKey = await SendAsync(client, HttpMethod.Put, path, admin.Token,
            etag: admin.ETag, body: new { role = AppRoles.Admin });
        await ExpectProblemAsync(missingKey, HttpStatusCode.BadRequest, "invalid_idempotency_key");
        using var unchanged = await SendAsync(client, HttpMethod.Put, path, admin.Token,
            key: "unchanged", etag: admin.ETag, body: new { role = AppRoles.Admin });
        Assert.Equal(HttpStatusCode.OK, unchanged.StatusCode);
        Assert.Equal(admin.ETag, unchanged.Headers.ETag?.ToString());
        var user = (await unchanged.Content.ReadFromJsonAsync<AdminUserListItemDto>(Ct))!;
        Assert.Equal(2, user.ClaimsSync?.DesiredVersion);
        Assert.Empty(host.Writes);
        Assert.Equal("unchanged", (await db.UserAuditLogs.SingleAsync(Ct)).OperationId);
    }

    /// <summary>互いに降格する二人が外部認可を並行通過しても、二件目の DB 確定を防ぐ。</summary>
    [SqlServerFact]
    public async Task ParallelDemotionsLeaveOneActiveAdmin()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var adminA = await host.SeedAsync(db, "admin-a");
        var adminB = await host.SeedAsync(db, "admin-b");
        using var client = CreateClient(host);
        host.SynchronizeTwoAuthorizations();

        var a = SendAsync(client, HttpMethod.Put, RolePath(adminB.Id), adminA.Token,
            key: "demote-b", etag: adminB.ETag, body: new { role = AppRoles.User });
        var b = SendAsync(client, HttpMethod.Put, RolePath(adminA.Id), adminB.Token,
            key: "demote-a", etag: adminA.ETag, body: new { role = AppRoles.User });
        using var responseA = await a;
        using var responseB = await b;

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Forbidden],
            new[] { responseA.StatusCode, responseB.StatusCode }.Order().ToArray());
        Assert.Equal(1, await db.Users.CountAsync(user =>
            user.Status == UserStatuses.Active && user.Role == AppRoles.Admin, Ct));
        Assert.Equal(1, await db.UserAuditLogs.CountAsync(row => row.IsOperationReceipt, Ct));
        Assert.Equal(1, await db.ClaimsSyncStates.CountAsync(state => state.DesiredVersion == 3, Ct));
    }

    /// <summary>同じ受付を並行送信してもバージョンを一度だけ増やし、同期を二重に実行しない。</summary>
    [SqlServerFact]
    public async Task ParallelReplayAcceptsOnlyOneRoleChange()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "admin");
        var target = await host.SeedAsync(db, "target");
        using var client = CreateClient(host);
        host.SynchronizeTwoAuthorizations();

        Task<HttpResponseMessage> DemoteAsync() => SendAsync(client, HttpMethod.Put, RolePath(target.Id), admin.Token,
            key: "concurrent-replay", etag: target.ETag, body: new { role = AppRoles.User });
        var first = DemoteAsync();
        var second = DemoteAsync();
        using var responseA = await first;
        using var responseB = await second;

        Assert.True(responseA.StatusCode is HttpStatusCode.OK or HttpStatusCode.Accepted);
        Assert.True(responseB.StatusCode is HttpStatusCode.OK or HttpStatusCode.Accepted);
        var state = await db.ClaimsSyncStates.AsNoTracking().SingleAsync(row => row.UserId == target.Id, Ct);
        Assert.Equal(3, state.DesiredVersion);
        Assert.Equal(ClaimsSyncStatuses.Synced, state.Status);
        Assert.Equal(["Claims", "Revoke"], host.Writes.ToArray());
        Assert.Equal("concurrent-replay", (await db.UserAuditLogs.SingleAsync(Ct)).OperationId);
    }

    /// <summary>成功監査を保存できない場合、ロールも同期予定も確定せず Firebase は呼ばれない。</summary>
    [SqlServerFact]
    public async Task AuditFailureRollsBackRoleAndSyncPlan()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var admin = await host.SeedAsync(db, "admin");
        var target = await host.SeedAsync(db, "target");
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE UserAuditLogs ADD CONSTRAINT CK_Fixture_NoRoleReceipt CHECK (Action <> N'RoleChange');
            """, Ct);
        using var client = CreateClient(host);

        using var failed = await SendAsync(client, HttpMethod.Put, RolePath(target.Id), admin.Token,
            key: "rollback", etag: target.ETag, body: new { role = AppRoles.User });
        await ExpectProblemAsync(failed, HttpStatusCode.ServiceUnavailable, "database_unavailable");
        var stored = await db.Users.AsNoTracking().SingleAsync(user => user.UserId == target.Id, Ct);
        Assert.Equal(AppRoles.Admin, stored.Role);
        Assert.Null(stored.SessionValidAfter);
        var state = await db.ClaimsSyncStates.AsNoTracking().SingleAsync(row => row.UserId == target.Id, Ct);
        Assert.Equal(2, state.DesiredVersion);
        Assert.Equal(ClaimsSyncStatuses.Synced, state.Status);
        Assert.False(await db.UserAuditLogs.AnyAsync(Ct));
        Assert.Empty(host.Writes);
    }

    private static HttpClient CreateClient(ApiHost host) => host.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    private static string RolePath(Guid userId) => $"{Path}/{userId}/role";
    private static string SyncPath(Guid userId) => $"{Path}/{userId}/claims-sync";

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path,
        string? token = null, string? key = null, string? etag = null, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (key is not null)
            request.Headers.Add("Idempotency-Key", key);
        if (etag is not null)
            request.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(etag));
        if (body is not null)
            request.Content = JsonContent.Create(body);
        return await client.SendAsync(request, Ct);
    }

    private static async Task ExpectProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains($"\"code\":\"{code}\"", body);
        Assert.Contains("\"traceId\"", body);
    }

    internal sealed class ApiHost(string? connection) : WebApplicationFactory<Program>
    {
        private readonly SdkFixture _signing = new();
        private readonly ConcurrentDictionary<string, string> _uidsByToken = new();
        private readonly ConcurrentDictionary<string, DateTimeOffset> _revocations = new();
        private Func<CancellationToken, Task>? _beforeVerify;
        internal ConcurrentDictionary<string, IReadOnlyDictionary<string, object>> Claims { get; } = new();
        internal ConcurrentQueue<string> Writes { get; } = new();
        internal bool FailClaimsWrite { get; set; }
        internal bool FailRevoke { get; set; }
        internal bool FailEnable { get; set; }
        internal string? FailVerificationForUid { get; set; }
        internal ConcurrentDictionary<string, bool> Disabled { get; } = new();
        internal TimeProvider? Clock { get; init; }
        internal bool InvitationRegistrationEnabled { get; init; } = true;
        internal bool UserInvitationsEnabled { get; init; }
        internal bool PasswordLoginEnabled { get; init; }
        internal bool InvitationApprovalEnabled { get; init; } = true;
        internal bool DocumentEnforcementEnabled { get; init; }
        internal Func<string, CancellationToken, Task>? BeforeUserRead { get; init; }
        internal Func<string, Task>? BeforeClaimsWrite { get; init; }
        internal ConcurrentDictionary<string, IReadOnlyList<FirebaseLinkedProvider>> Providers { get; } = new();
        internal ConcurrentDictionary<string, (string Email, bool Verified)> ApplicantEmails { get; } = new();
        internal ILoggerProvider? CapturedLogs { get; init; }
        internal IThumbnailStorageService ThumbnailStorage { get; init; } = Mock.Of<IThumbnailStorageService>(MockBehavior.Strict);
        internal UserManager.API.Infrastructure.Storage.DocumentMarkdownStorage? MarkdownStorage { get; init; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseContentRoot(System.IO.Path.GetDirectoryName(typeof(Program).Assembly.Location)!);
            builder.ConfigureLogging(logging =>
            {
                logging.ClearProviders();
                if (CapturedLogs is not null)
                    logging.AddProvider(CapturedLogs);
            });
            builder.ConfigureServices(services =>
            {
                Program.AddLegacySqlTestDatabase(services, connection);
                if (connection is not null)
                    services.AddControllers().AddApplicationPart(typeof(LifecycleReaderTestController).Assembly);
                services.AddSingleton(CreateFirebase());
                if (Clock is not null)
                    services.AddSingleton<TimeProvider>(Clock);
                services.AddSingleton(ThumbnailStorage);
                if (MarkdownStorage is not null)
                    services.AddSingleton(MarkdownStorage);
                services.AddHttpClient("FirebaseSigningKeys").ConfigurePrimaryHttpMessageHandler(_signing.CreateTransport);
            });
        }

        protected override IHost CreateHost(IHostBuilder builder)
        {
            // Program が Build 前に読む構成を、並列実行しないテストコレクション内だけで設定する。
            builder.UseEnvironment("Testing");
            var settings = new Dictionary<string, string?>
            {
                ["AzureAd__Instance"] = "https://login.microsoftonline.com/",
                ["AzureAd__TenantId"] = "11111111-1111-1111-1111-111111111111",
                ["AzureAd__ClientId"] = "22222222-2222-2222-2222-222222222222",
                ["BlobStorage__ConnectionString"] = "UseDevelopmentStorage=true",
                ["Migrations__RunOnStartup"] = "false",
                ["Firebase__ProjectId"] = CredentialFile.Project,
                ["Firebase__EnablePasswordLogin"] = PasswordLoginEnabled ? "true" : null,
                ["Firebase__PasswordLoginProjectId"] = PasswordLoginEnabled ? CredentialFile.Project : null,
                ["FirebaseAdmin__Enabled"] = (connection is not null).ToString(),
                ["InvitationRegistration__Enabled"] = (connection is not null && InvitationRegistrationEnabled).ToString(),
                ["UserInvitations__Enabled"] = UserInvitationsEnabled.ToString(),
                ["InvitationApproval__Enabled"] = InvitationApprovalEnabled.ToString(),
                ["Documents__EnforcementEnabled"] = DocumentEnforcementEnabled.ToString(),
                ["FirebaseAdmin__CredentialSource"] = "ServiceAccountFile",
                ["FirebaseAdmin__CredentialFile"] = System.IO.Path.GetFullPath("synthetic-unused-service-account.json"),
                ["ConnectionStrings__DefaultConnection"] = connection
            };
            var original = settings.Keys.ToDictionary(key => key, Environment.GetEnvironmentVariable);
            try
            {
                foreach (var (key, value) in settings)
                    Environment.SetEnvironmentVariable(key, value);
                return base.CreateHost(builder);
            }
            finally
            {
                foreach (var (key, value) in original)
                    Environment.SetEnvironmentVariable(key, value);
            }
        }

        internal async Task<Actor> SeedAsync(UserDbContext db, string uid, string role = AppRoles.Admin, bool bound = true)
        {
            var user = new User { UserName = uid, Email = uid + "@example.test", Role = role };
            db.Users.Add(user);
            await db.SaveChangesAsync(Ct);
            if (bound)
            {
                db.UserIdentities.Add(new UserIdentity { UserId = user.UserId, ExternalUserId = uid, Issuer = Issuer });
                db.ClaimsSyncStates.Add(new ClaimsSyncState
                {
                    UserId = user.UserId, DesiredVersion = 2, SyncedVersion = 2,
                    Status = ClaimsSyncStatuses.Synced, PendingActions = ClaimsSyncActions.None
                });
                await db.SaveChangesAsync(Ct);
                Claims[uid] = new Dictionary<string, object>
                {
                    ["app_user_id"] = user.UserId.ToString("D"), ["claims_version"] = 2L, ["role"] = role
                };
            }

            var actor = new Actor(user.UserId, uid, $"\"{Convert.ToBase64String(user.RowVersion)}\"", "");
            return actor with { Token = SignToken(actor, role, version: 2) };
        }

        internal string SignToken(Actor actor, string role, long version, long? authTime = null)
        {
            var token = _signing.Token(appUserId: actor.Id, role: role, version: version, uid: actor.Uid, authTime: authTime, nowOverride: Clock?.GetUtcNow());
            _uidsByToken[token] = actor.Uid;
            return token;
        }

        internal string SignInWithoutAppClaims(string uid, string provider = "google.com", bool? emailVerified = null)
        {
            var token = _signing.Token(uid: uid, provider: provider, nowOverride: Clock?.GetUtcNow(), emailVerified: emailVerified);
            _uidsByToken[token] = uid;
            return token;
        }

        internal void SynchronizeTwoAuthorizations()
        {
            var arrivals = 0;
            var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _beforeVerify = ct =>
            {
                if (Interlocked.Increment(ref arrivals) == 2)
                    both.TrySetResult();
                return both.Task.WaitAsync(ct);
            };
        }

        internal IFirebaseUserAdmin CreateFirebase()
        {
            var firebase = new Mock<IFirebaseUserAdmin>(MockBehavior.Strict);
            firebase.Setup(sdk => sdk.VerifyIdTokenAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns(async (string token, CancellationToken ct) =>
                {
                    if (_beforeVerify is not null)
                        await _beforeVerify(ct);
                    var uid = _uidsByToken[token];
                    if (uid == FailVerificationForUid)
                        return Result.FromException<FirebaseVerifiedIdentity>(new FirebaseAdminOperationException(FirebaseAdminFailure.Unavailable));
                    if (Disabled.GetValueOrDefault(uid))
                        return Result.FromException<FirebaseVerifiedIdentity>(new FirebaseAdminOperationException(FirebaseAdminFailure.UserDisabled));
                    var (email, verified) = ApplicantEmails.GetValueOrDefault(uid);
                    return Result.FromValue(new FirebaseVerifiedIdentity
                    {
                        Uid = uid, Email = email, EmailVerified = verified,
                        Providers = Providers.GetValueOrDefault(uid) ??
                            [new FirebaseLinkedProvider("google.com", "subject-" + uid, email ?? uid + "@example.test")]
                    });
                });
            firebase.Setup(sdk => sdk.GetUserAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns(async (string uid, CancellationToken ct) =>
                {
                    if (BeforeUserRead is not null)
                        await BeforeUserRead(uid, ct);
                    return Result.FromValue(new FirebaseUserSnapshot
                    {
                        Uid = uid, CustomClaims = Claims.GetValueOrDefault(uid) ?? new Dictionary<string, object>(),
                        Disabled = Disabled.GetValueOrDefault(uid),
                        TokensValidAfter = _revocations.GetValueOrDefault(uid, DateTimeOffset.UnixEpoch)
                    });
                });
            firebase.Setup(sdk => sdk.SetCustomClaimsAsync(It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, object>>(),
                    It.IsAny<CancellationToken>()))
                .Returns(async (string uid, IReadOnlyDictionary<string, object> claims, CancellationToken ct) =>
                {
                    if (BeforeClaimsWrite is not null)
                        await BeforeClaimsWrite(uid).WaitAsync(ct);
                    Writes.Enqueue("Claims");
                    if (FailClaimsWrite)
                        return Result.FromException<bool>(new FirebaseAdminOperationException(FirebaseAdminFailure.PermissionDenied));
                    Claims[uid] = claims;
                    return Result.FromValue(true);
                });
            firebase.Setup(sdk => sdk.SetDisabledAsync(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string uid, bool disabled, CancellationToken _) =>
                {
                    Writes.Enqueue(disabled ? "Disable" : "Enable");
                    if (!disabled && FailEnable)
                        return Result.FromException<bool>(new FirebaseAdminOperationException(FirebaseAdminFailure.PermissionDenied));
                    Disabled[uid] = disabled;
                    return Result.FromValue(true);
                });
            firebase.Setup(sdk => sdk.RevokeRefreshTokensAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string uid, CancellationToken _) =>
                {
                    Writes.Enqueue("Revoke");
                    if (FailRevoke)
                        return Result.FromException<bool>(new FirebaseAdminOperationException(FirebaseAdminFailure.PermissionDenied));
                    _revocations[uid] = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                    return Result.FromValue(true);
                });
            return firebase.Object;
        }

        /// <summary>テストホストと署名鍵を破棄する。</summary>
        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            _signing.Dispose();
        }
    }

    internal sealed record Actor(Guid Id, string Uid, string ETag, string Token);
}
