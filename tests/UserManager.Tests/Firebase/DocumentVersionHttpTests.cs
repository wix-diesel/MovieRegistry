using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using UserManager.API.Application.Services;
using UserManager.API.Domain.Entities;
using ApiHost = UserManager.Tests.Firebase.AdminUsersHttpTests.ApiHost;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

/// <summary>文書の公開範囲と認証を HTTP 経由で検証する。</summary>
[Collection("Firebase Admin environment")]
public sealed class DocumentVersionHttpTests
{
    private const string Terms = "/api/v1/documents/Terms/versions/";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>未認証の場合は文書を照会できない。</summary>
    [Fact]
    public async Task AnonymousRequestIsRejected()
    {
        await using var host = new ApiHost(null);
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var response = await client.GetAsync(Terms + "1", Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    /// <summary>未登録者は施行前の公開版を取得でき、未公開と不存在は区別できない。</summary>
    [SqlServerFact]
    public async Task SqlServerReturnsOnlyPublishedVersionsBeforeRegistration()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new("Bearer", host.SignInWithoutAppClaims("unbound"));
        var today = DateTime.UtcNow.Date;
        db.DocumentVersions.AddRange(
            new DocumentVersion
            {
                Kind = "Terms", Version = 1, Body = "本文", Changes = "初版",
                PublishedAt = today.AddDays(-1), EffectiveAt = today.AddDays(1), RequiresAction = true
            },
            new DocumentVersion
            {
                Kind = "Terms", Version = 2, Body = "未公開", Changes = "改訂",
                PublishedAt = today.AddDays(2), EffectiveAt = today.AddDays(3), RequiresAction = true
            });
        await db.SaveChangesAsync(Ct);

        using var response = await client.GetAsync(Terms + "1", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var document = await response.Content.ReadFromJsonAsync<DocumentVersionDto>(Ct);
        Assert.Equal(new DocumentVersionDto("Terms", 1, "本文", "初版", today.AddDays(-1),
            today.AddDays(1), null, true), document);
        Assert.Equal(DateTimeKind.Utc, document!.PublishedAt.Kind);

        foreach (var version in new[] { 2, 3 })
        {
            using var missing = await client.GetAsync(Terms + version, Ct);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.True(missing.Headers.CacheControl?.NoStore);
            var problem = await missing.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
            Assert.Equal(404, problem!.Status);
            Assert.Null(problem.Detail);
        }
    }

    /// <summary>未対応の登録者にも公開済みの取消版と任意区分を返す。</summary>
    [SqlServerFact]
    public async Task SqlServerReturnsCancelledVersionWithoutUserAction()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var actor = await host.SeedAsync(db, "reader", AppRoles.User);
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new("Bearer", actor.Token);
        var today = DateTime.UtcNow.Date;
        db.DocumentVersions.Add(new DocumentVersion
        {
            Kind = "Privacy", Version = 2, Body = "本文", Changes = "補足",
            PublishedAt = today.AddDays(-2), EffectiveAt = today.AddDays(1),
            CancelledAt = today.AddDays(-1), RequiresAction = false
        });
        await db.SaveChangesAsync(Ct);

        using var response = await client.GetAsync("/api/v1/documents/Privacy/versions/2", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(new DocumentVersionDto("Privacy", 2, "本文", "補足", today.AddDays(-2),
            today.AddDays(1), today.AddDays(-1), false), await response.Content.ReadFromJsonAsync<DocumentVersionDto>(Ct));
    }
}
