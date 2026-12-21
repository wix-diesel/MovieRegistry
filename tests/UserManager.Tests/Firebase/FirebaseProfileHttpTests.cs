using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Moq;
using UserManager.API.Application.DTOs;
using UserManager.API.Application.Interfaces;
using UserManager.API.Domain.Entities;
using static MovieCollector.Shared.Authorization.AuthorizationCheckContract;
using ApiHost = UserManager.Tests.Firebase.AdminUsersHttpTests.ApiHost;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

/// <summary>Firebase プロフィールを実際の HTTP パイプラインと SQL Server で検証する。</summary>
[Collection("Firebase Admin environment")]
public sealed class FirebaseProfileHttpTests
{
    private const string Users = "/api/v1/users";
    private const string Me = Users + "/me";
    private const string Thumbnail = Me + "/thumbnail";
    private const int MaxSize = 5 * 1024 * 1024;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>文書判定を直呼びの更新・管理・既登録プロフィールに適用し、初版免除と改定を照合する。</summary>
    [SqlServerFact]
    public async Task SqlServerCurrentOperationsAndRegisteredProfileRequireEffectiveDocuments()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString()) { DocumentEnforcementEnabled = true };
        var admin = await host.SeedAsync(db, "document-admin");
        var member = await host.SeedAsync(db, "document-member", AppRoles.User);
        var signedIn = host.SignInWithoutAppClaims(member.Uid);
        db.DocumentVersions.AddRange(DocumentVersion("Terms", 1), DocumentVersion("Privacy", 1));
        await db.SaveChangesAsync(Ct);
        using var client = CreateClient(host);
        const string adminUsers = "/api/v1/admin/users";

        await ExpectProblemAsync(HttpMethod.Get, Me, signedIn, HttpStatusCode.Forbidden, DocumentActionRequired);
        await ExpectProblemAsync(HttpMethod.Post, Users, signedIn, HttpStatusCode.Forbidden, DocumentActionRequired);
        await ExpectProblemAsync(HttpMethod.Get, adminUsers, admin.Token, HttpStatusCode.Forbidden, DocumentActionRequired);
        using (var update = await UpdateAsync())
            await AssertProblemAsync(update, HttpStatusCode.Forbidden, DocumentActionRequired);
        var user = await db.Users.SingleAsync(row => row.UserId == member.Id, Ct);
        Assert.Null(user.LastLoginAt);
        Assert.Equal("document-member", user.UserName);
        Assert.False(await db.UserAuditLogs.AnyAsync(Ct));

        db.InitialDocumentExemptions.AddRange(
            new InitialDocumentExemption { UserId = member.Id, Kind = "Terms" },
            new InitialDocumentExemption { UserId = member.Id, Kind = "Privacy" });
        await db.SaveChangesAsync(Ct);
        using (var profile = await SendAsync(client, HttpMethod.Get, Me, signedIn))
            Assert.Equal(member.Id, (await ReadProfileAsync(profile)).UserId);
        using (var profile = await SendAsync(client, HttpMethod.Post, Users, signedIn))
            Assert.Equal(member.Id, (await ReadProfileAsync(profile)).UserId);
        using (var update = await UpdateAsync())
            Assert.Equal("変更後の名前", (await ReadProfileAsync(update)).UserName);

        db.DocumentVersions.Add(DocumentVersion("Terms", 2));
        await db.SaveChangesAsync(Ct);
        await ExpectProblemAsync(HttpMethod.Get, Me, signedIn, HttpStatusCode.Forbidden, DocumentActionRequired);
        using (var update = await UpdateAsync())
            await AssertProblemAsync(update, HttpStatusCode.Forbidden, DocumentActionRequired);

        await db.Entry(user).ReloadAsync(Ct);
        user.Status = UserStatuses.Suspended;
        await db.SaveChangesAsync(Ct);
        using var suspended = await UpdateAsync();
        Assert.Equal(HttpStatusCode.Forbidden, suspended.StatusCode);
        Assert.DoesNotContain(DocumentActionRequired, await suspended.Content.ReadAsStringAsync(Ct));

        Task<HttpResponseMessage> UpdateAsync() => SendAsync(client, HttpMethod.Put, Me, member.Token,
            JsonContent.Create(new { userName = "変更後の名前", email = "member@example.test" }));

        async Task ExpectProblemAsync(HttpMethod method, string path, string token, HttpStatusCode expected, string code)
        {
            using var response = await SendAsync(client, method, path, token);
            await AssertProblemAsync(response, expected, code);
        }
    }

    /// <summary>判定不能時は通常操作を拒否し、未登録案内と招待・旧本人確認・文書操作を利用できる。</summary>
    [SqlServerFact]
    public async Task SqlServerUnavailableDocumentsDoNotBlockRegistrationAndRecoveryRoutes()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString())
        {
            DocumentEnforcementEnabled = true, UserInvitationsEnabled = true
        };
        var admin = await host.SeedAsync(db, "document-admin");
        var member = await host.SeedAsync(db, "document-member", AppRoles.User);
        var unregistered = host.SignInWithoutAppClaims("unregistered-user");
        using var client = CreateClient(host);

        await ExpectAsync(HttpMethod.Get, Me, unregistered, HttpStatusCode.NotFound, "profile_not_found");
        await ExpectAsync(HttpMethod.Post, Users, unregistered, HttpStatusCode.Forbidden, "invitation_required");
        await ExpectAsync(HttpMethod.Get, Me, admin.Token, HttpStatusCode.ServiceUnavailable, DocumentsUnavailable);
        await ExpectAsync(HttpMethod.Post, Users, admin.Token, HttpStatusCode.ServiceUnavailable, DocumentsUnavailable);
        await ExpectAsync(HttpMethod.Get, "/api/v1/admin/users", admin.Token, HttpStatusCode.ServiceUnavailable, DocumentsUnavailable);
        host.FailVerificationForUid = admin.Uid;
        await ExpectAsync(HttpMethod.Get, "/api/v1/admin/users", admin.Token, HttpStatusCode.ServiceUnavailable, "authorization_unavailable");
        host.FailVerificationForUid = null;

        await ExpectAsync(HttpMethod.Get, "/api/v1/admin/invitations", admin.Token, HttpStatusCode.OK);
        await ExpectAsync(HttpMethod.Get, Me + "/invitation-permission", member.Token, HttpStatusCode.OK);
        await ExpectAsync(HttpMethod.Get, Me + "/registration", unregistered, HttpStatusCode.OK);
        var invitation = Guid.NewGuid();
        await ExpectAsync(HttpMethod.Post, $"/api/v1/invitations/{invitation}/verify",
            unregistered, HttpStatusCode.BadRequest, "invalid_idempotency_key",
            JsonContent.Create(new InvitationVerifyDto { Code = "123456" }));
        await ExpectAsync(HttpMethod.Post, $"/api/v1/admin/invitations/{invitation}/mailbox-challenge",
            admin.Token, HttpStatusCode.BadRequest, "invalid_idempotency_key");
        await ExpectAsync(HttpMethod.Post, $"/api/v1/admin/invitations/{invitation}/mailbox-challenge",
            member.Token, HttpStatusCode.Forbidden, "admin_required");
        await ExpectAsync(HttpMethod.Post, $"/api/v1/admin/invitations/{invitation}/approve",
            admin.Token, HttpStatusCode.BadRequest, "invalid_idempotency_key",
            JsonContent.Create(new AdminInvitationApproveDto("candidate", "123456", "Mailbox", "確認済み")));

        db.DocumentVersions.AddRange(DocumentVersion("Terms", 1), DocumentVersion("Privacy", 1));
        await db.SaveChangesAsync(Ct);
        var signedIn = host.SignInWithoutAppClaims(member.Uid);
        await ExpectAsync(HttpMethod.Get, "/api/v1/documents/Terms/versions/1", signedIn, HttpStatusCode.OK);
        await ExpectAsync(HttpMethod.Get, Me + "/documents", signedIn, HttpStatusCode.OK);
        await ExpectAsync(HttpMethod.Post, Me + "/document-actions", signedIn, HttpStatusCode.OK, content: JsonContent.Create(new
        {
            actions = new[] { new DocumentActionSubmissionDto("Terms", 1, "Agree", true), new("Privacy", 1, "Acknowledge", true) }
        }));
        await ExpectAsync(HttpMethod.Get, Me, signedIn, HttpStatusCode.OK);

        await db.Database.ExecuteSqlRawAsync("EXEC sp_rename N'dbo.DocumentActions', N'UnavailableActions';", Ct);
        await ExpectAsync(HttpMethod.Get, Me, signedIn, HttpStatusCode.ServiceUnavailable, DocumentsUnavailable);
        await ExpectAsync(HttpMethod.Get, "/api/v1/admin/users", admin.Token, HttpStatusCode.ServiceUnavailable, DocumentsUnavailable);

        async Task ExpectAsync(HttpMethod method, string path, string token, HttpStatusCode expected, string? code = null,
            HttpContent? content = null)
        {
            using var response = await SendAsync(client, method, path, token, content);
            if (code is null)
                Assert.Equal(expected, response.StatusCode);
            else
                await AssertProblemAsync(response, expected, code);
        }
    }

    /// <summary>登録状態と DB 障害を区別し、旧自己登録の書込みを拒否する。</summary>
    [SqlServerFact]
    public async Task SignedInProfileDistinguishesBindingStatusAndDatabaseFailure()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var actor = await host.SeedAsync(db, "profile", AppRoles.User);
        var unboundToken = host.SignInWithoutAppClaims("unbound");
        var token = host.SignInWithoutAppClaims(actor.Uid);
        using var client = CreateClient(host);

        using var notFound = await SendAsync(client, HttpMethod.Get, Me, unboundToken);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        using var forbidden = await SendAsync(client, HttpMethod.Post, Users, unboundToken,
            JsonContent.Create(new { userName = "Fixture" }));
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Contains("invitation_required", await forbidden.Content.ReadAsStringAsync(Ct));

        using var registered = await SendAsync(client, HttpMethod.Post, Users, token,
            JsonContent.Create(new { userName = "Ignored" }));
        Assert.Equal(actor.Id, (await ReadProfileAsync(registered)).UserId);
        var user = await db.Users.SingleAsync(Ct);
        Assert.Null(user.LastLoginAt);
        var previousUpdate = user.UpdatedAt;

        using var first = await SendAsync(client, HttpMethod.Get, Me, token);
        var profile = await ReadProfileAsync(first);
        Assert.Equal(UserStatuses.Active, profile.Status);
        Assert.Equal(2, profile.ClaimsSync?.DesiredVersion);
        Assert.True(first.Headers.CacheControl?.NoStore);
        await db.Entry(user).ReloadAsync(Ct);
        var firstLogin = Assert.IsType<DateTime>(user.LastLoginAt);
        Assert.Equal(previousUpdate, user.UpdatedAt);

        using var repeated = await SendAsync(client, HttpMethod.Get, Me, token);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(first.Headers.ETag, repeated.Headers.ETag);
        await db.Entry(user).ReloadAsync(Ct);
        Assert.Equal(firstLogin, user.LastLoginAt);

        user.Status = UserStatuses.Suspended;
        await db.SaveChangesAsync(Ct);
        using var suspended = await SendAsync(client, HttpMethod.Get, Me, token);
        Assert.Equal(UserStatuses.Suspended, (await ReadProfileAsync(suspended)).Status);
        using var suspendedWrite = await SendAsync(client, HttpMethod.Put, Me, actor.Token,
            JsonContent.Create(new { userName = "Denied", email = "denied@example.test" }));
        Assert.Equal(HttpStatusCode.Forbidden, suspendedWrite.StatusCode);

        await db.Database.ExecuteSqlRawAsync("EXEC sp_rename N'dbo.UserIdentities', N'UnavailableIdentities';", Ct);
        using var unavailable = await SendAsync(client, HttpMethod.Get, Me, token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Contains("profile_unavailable", await unavailable.Content.ReadAsStringAsync(Ct));
        using var unavailableRegistration = await SendAsync(client, HttpMethod.Post, Users, token,
            JsonContent.Create(new { userName = "Fixture" }));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailableRegistration.StatusCode);
        Assert.Equal(1, await db.Users.CountAsync(Ct));
    }

    /// <summary>連絡先変更を認証情報から分離し、別人の内部 ID と古い ETag を拒否する。</summary>
    [SqlServerFact]
    public async Task ProfileUpdateChangesOnlyContactFieldsForCurrentOwner()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var actor = await host.SeedAsync(db, "writer", AppRoles.Writer);
        var other = await host.SeedAsync(db, "other", AppRoles.Admin);
        var otherIdToken = host.SignToken(actor with { Id = other.Id }, AppRoles.Admin, version: 2);
        using var client = CreateClient(host);

        using var denied = await SendAsync(client, HttpMethod.Put, Me, otherIdToken,
            JsonContent.Create(new { userName = "Denied", email = "denied@example.test" }));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        using var update = await SendAsync(client, HttpMethod.Put, Me, actor.Token, JsonContent.Create(new
        {
            userName = "Changed",
            email = "changed@example.test",
            userId = other.Id,
            role = AppRoles.Admin
        }), actor.ETag);
        var profile = await ReadProfileAsync(update);
        Assert.Equal(actor.Id, profile.UserId);
        Assert.Equal("Changed", profile.UserName);
        Assert.Equal("changed@example.test", profile.Email);
        Assert.Equal(AppRoles.Writer, profile.Role);

        using var unchanged = await SendAsync(client, HttpMethod.Get, Me, host.SignInWithoutAppClaims(actor.Uid));
        Assert.Equal(actor.Id, (await ReadProfileAsync(unchanged)).UserId);
        using var stale = await SendAsync(client, HttpMethod.Put, Me, actor.Token,
            JsonContent.Create(new { userName = "Stale", email = "stale@example.test" }), actor.ETag);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);

        var binding = await db.UserIdentities.AsNoTracking().SingleAsync(row => row.UserId == actor.Id, Ct);
        Assert.Equal(actor.Uid, binding.ExternalUserId);
        var sync = await db.ClaimsSyncStates.AsNoTracking().SingleAsync(row => row.UserId == actor.Id, Ct);
        Assert.Equal(2, sync.DesiredVersion);
        Assert.Equal("other@example.test", (await db.Users.AsNoTracking().SingleAsync(row => row.UserId == other.Id, Ct)).Email);
        var audit = await db.UserAuditLogs.SingleAsync(Ct);
        Assert.Equal(UserAuditActions.ProfileUpdate, audit.Action);
        Assert.Equal(actor.Id, audit.ActorUserId);
        Assert.Null(audit.TargetEmail);
        Assert.Empty(host.Writes);
    }

    /// <summary>既存画像を匿名で配信し、本人の有効な 5 MiB の画像だけを同じキーへ保存する。</summary>
    [SqlServerFact]
    public async Task ThumbnailPreservesAnonymousRouteAndExistingBlobKey()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var storage = new Mock<IThumbnailStorageService>(MockBehavior.Strict);
        await using var host = new ApiHost(db.Database.GetConnectionString()) { ThumbnailStorage = storage.Object };
        var actor = await host.SeedAsync(db, "thumbnail", AppRoles.User);
        var other = await host.SeedAsync(db, "other-thumbnail", AppRoles.User);
        var blob = $"thumbnails/{actor.Id}";
        var user = await db.Users.SingleAsync(row => row.UserId == actor.Id, Ct);
        user.ThumbnailUrl = blob;
        await db.SaveChangesAsync(Ct);
        byte[] original = [0xff, 0xd8, 0xff, 0x01];
        storage.Setup(s => s.DownloadAsync(blob, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => (new MemoryStream(original), "image/jpeg"));
        storage.Setup(s => s.UploadAsync(blob, It.Is<Stream>(stream => stream.Length == MaxSize && stream.Position == 0),
            "image/jpeg", It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        using var client = CreateClient(host);

        using var existing = await client.GetAsync($"{Users}/{actor.Id}/thumbnail?v=legacy", Ct);
        Assert.Equal(HttpStatusCode.OK, existing.StatusCode);
        Assert.True(existing.Headers.CacheControl?.Public);
        Assert.Equal(TimeSpan.FromMinutes(5), existing.Headers.CacheControl?.MaxAge);
        Assert.Equal(original, await existing.Content.ReadAsByteArrayAsync(Ct));

        using var anonymous = await SendAsync(client, HttpMethod.Post, Thumbnail, null, Image(20));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        var otherIdToken = host.SignToken(actor with { Id = other.Id }, AppRoles.User, version: 2);
        using var denied = await SendAsync(client, HttpMethod.Post, Thumbnail, otherIdToken, Image(20));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var invalid = await SendAsync(client, HttpMethod.Post, Thumbnail, actor.Token, Image(20, valid: false));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var tooLarge = await SendAsync(client, HttpMethod.Post, Thumbnail, actor.Token, Image(MaxSize + 1));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooLarge.StatusCode);

        using var upload = await SendAsync(client, HttpMethod.Post, Thumbnail, actor.Token, Image(MaxSize));
        var profile = await ReadProfileAsync(upload);
        Assert.StartsWith($"{Users}/{actor.Id}/thumbnail?v=", profile.ThumbnailUrl);
        Assert.Equal(blob, (await db.Users.AsNoTracking().SingleAsync(row => row.UserId == actor.Id, Ct)).ThumbnailUrl);
        Assert.Equal(UserAuditActions.ThumbnailUpdate, (await db.UserAuditLogs.SingleAsync(Ct)).Action);

        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE UserAuditLogs WITH NOCHECK ADD CONSTRAINT CK_Fixture_ProfileAudit CHECK (Action <> N'ThumbnailUpdate');", Ct);
        using var failed = await SendAsync(client, HttpMethod.Post, Thumbnail, actor.Token, Image(MaxSize));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        storage.Verify(s => s.UploadAsync(blob, It.IsAny<Stream>(), "image/jpeg", It.IsAny<CancellationToken>()), Times.Once);
        storage.Verify(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static HttpClient CreateClient(ApiHost host) => host.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false
    });

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path,
        string? token, HttpContent? content = null, string? etag = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (etag is not null)
            request.Headers.IfMatch.ParseAdd(etag);
        return await client.SendAsync(request, Ct);
    }

    private static async Task<UserDto> ReadProfileAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.IsType<UserDto>(await response.Content.ReadFromJsonAsync<UserDto>(Ct));
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode expected, string code)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(code, body.GetProperty("code").GetString());
        if (expected == HttpStatusCode.ServiceUnavailable)
            Assert.Equal(TimeSpan.FromSeconds(60), response.Headers.RetryAfter?.Delta);
    }

    private static DocumentVersion DocumentVersion(string kind, int version)
    {
        var effectiveAt = DateTime.UtcNow.Date.AddDays(version - 3);
        return new DocumentVersion
        {
            Kind = kind, Version = version, PublishedAt = effectiveAt, EffectiveAt = effectiveAt,
            Body = "文書本文", Changes = "変更点", RequiresAction = true
        };
    }

    private static MultipartFormDataContent Image(int length, bool valid = true)
    {
        var bytes = new byte[length];
        if (valid)
        {
            bytes[0] = 0xff;
            bytes[1] = 0xd8;
            bytes[2] = 0xff;
        }

        return new MultipartFormDataContent { { new ByteArrayContent(bytes), "thumbnail", "fixture.jpg" } };
    }
}
