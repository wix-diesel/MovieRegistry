using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using UserManager.API.Application.DTOs;
using UserManager.API.Domain.Entities;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

public sealed partial class AdminUsersHttpTests
{
    private const string MemberInvitationsPath = "/api/v1/users/me/invitations";
    private const string MemberPermissionPath = "/api/v1/users/me/invitation-permission";

    /// <summary>初期設定では一般ユーザー向け招待と権限変更の経路を公開しない。</summary>
    [Fact]
    public async Task MemberInvitationsDisabledByDefault()
    {
        await using var host = new ApiHost("Server=localhost;Database=unused;Integrated Security=True");
        using var client = CreateClient(host);
        using var permission = await SendAsync(client, HttpMethod.Get, MemberPermissionPath);
        using var issue = await SendAsync(client, HttpMethod.Post, MemberInvitationsPath);
        using var grant = await SendAsync(client, HttpMethod.Put, $"{Path}/{Guid.NewGuid()}/invitation-permission");
        Assert.Equal(HttpStatusCode.NotFound, permission.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, issue.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, grant.StatusCode);
    }

    /// <summary>機能を有効化しても匿名利用者に権限の取得・変更・発行を許可しない。</summary>
    [Fact]
    public async Task MemberInvitationsRequireAuthentication()
    {
        await using var host = new ApiHost("Server=localhost;Database=unused;Integrated Security=True")
        {
            UserInvitationsEnabled = true,
            InvitationApprovalEnabled = false
        };
        using var client = CreateClient(host);
        using var permission = await SendAsync(client, HttpMethod.Get, MemberPermissionPath);
        using var issue = await SendAsync(client, HttpMethod.Post, MemberInvitationsPath);
        using var grant = await SendAsync(client, HttpMethod.Put, $"{Path}/{Guid.NewGuid()}/invitation-permission");
        Assert.Equal(HttpStatusCode.Unauthorized, permission.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, issue.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, grant.StatusCode);
    }

    /// <summary>管理者だけが付与・取消でき、許可した本人だけが一般会員を招待できる。</summary>
    [SqlServerFact]
    public async Task SqlServerMemberInvitationRequiresGrantAndUsesVerifiedRegistration()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await SeedInvitationDocumentsAsync(db);
        await using var host = new ApiHost(db.Database.GetConnectionString()) { UserInvitationsEnabled = true };
        var admin = await host.SeedAsync(db, "invite-admin");
        var member = await host.SeedAsync(db, "inviter", AppRoles.User);
        const string uid = "new-member";
        const string email = uid + "@example.test";
        var recipient = host.SignInWithoutAppClaims(uid);
        host.ApplicantEmails[uid] = (email, true);
        using var client = CreateClient(host);
        var path = $"{Path}/{member.Id}/invitation-permission";

        using var self = await SendAsync(client, HttpMethod.Put, path, member.Token, "self", member.ETag, new { canInvite = true });
        Assert.Equal(HttpStatusCode.Forbidden, self.StatusCode);
        using var denied = await SendAsync(client, HttpMethod.Post, MemberInvitationsPath, member.Token, "before", body: new { email });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        using var grant = await SendAsync(client, HttpMethod.Put, path, admin.Token, "grant", member.ETag, new { canInvite = true });
        Assert.Equal(HttpStatusCode.OK, grant.StatusCode);
        var updated = (await grant.Content.ReadFromJsonAsync<AdminUserListItemDto>(Ct))!;
        Assert.True(updated.CanInvite);
        Assert.Equal(AppRoles.User, updated.Role);
        using var permission = await SendAsync(client, HttpMethod.Get, MemberPermissionPath, member.Token);
        Assert.True((await permission.Content.ReadFromJsonAsync<UserInvitationPermissionDto>(Ct))!.CanInvite);

        using var escalation = await SendAsync(client, HttpMethod.Post, MemberInvitationsPath, member.Token, "bad",
            body: new { email, initialRole = AppRoles.Admin, targetUserId = admin.Id });
        Assert.Equal(HttpStatusCode.BadRequest, escalation.StatusCode);
        using var issue = await SendAsync(client, HttpMethod.Post, MemberInvitationsPath, member.Token, "issue", body: new { email });
        var issued = await ReadIssuedAsync(issue, HttpStatusCode.Created);
        var invitation = await LoadInvitationAsync(db, issued.InvitationId);
        Assert.Equal(member.Id, invitation.CreatedBy);
        Assert.Equal(AppRoles.User, invitation.InitialRole);
        Assert.Null(invitation.TargetUserId);
        using var retry = await SendAsync(client, HttpMethod.Post, MemberInvitationsPath, member.Token, "issue", body: new { email });
        Assert.Null((await ReadIssuedAsync(retry, HttpStatusCode.OK)).Url);

        var token = ReadToken(issued);
        using var accepted = await ApplyAsync(client, recipient, token, "accept");
        Assert.Equal(UserStatuses.Active, (await ReadRegistrationAsync(accepted, HttpStatusCode.OK)).Status);
        Assert.Equal(AppRoles.User, host.Claims[uid]["role"]);
        Assert.False(await db.FriendRegistrations.AnyAsync(Ct));
        await ExpectAcceptProblemAsync(client, host.SignInWithoutAppClaims("another"), token, "reuse",
            HttpStatusCode.Gone, "invitation_unavailable");

        using var second = await SendAsync(client, HttpMethod.Post, MemberInvitationsPath, member.Token, "expire", body: new { email });
        var expired = await ReadIssuedAsync(second, HttpStatusCode.Created);
        await db.UserInvitations.Where(row => row.Id == expired.InvitationId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(row => row.ExpiresAt, DateTime.UtcNow.AddHours(-1)), Ct);
        await ExpectAcceptProblemAsync(client, host.SignInWithoutAppClaims("expired"), ReadToken(expired), "expired",
            HttpStatusCode.Gone, "invitation_unavailable");

        using var revoke = await SendAsync(client, HttpMethod.Put, path, admin.Token, "revoke", updated.ETag, new { canInvite = false });
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        using var after = await SendAsync(client, HttpMethod.Post, MemberInvitationsPath, member.Token, "after", body: new { email });
        Assert.Equal(HttpStatusCode.Forbidden, after.StatusCode);
    }
}
