using System.Net;
using System.Net.Http.Json;
using System.Text;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Hosting;
using Moq;
using UserManager.API.Application.Services;
using UserManager.API.Cli;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructure.Storage;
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

    /// <summary>移行前に DB へ保存された公開版を未登録者も取得でき、未公開と不存在は区別できない。</summary>
    [SqlServerFact]
    public async Task SqlServerReturnsOnlyPublishedVersionsBeforeRegistration()
    {
        await using var database = await TestDatabase.CreateAsync(migrate: false);
        await using var db = database.Open();
        await db.GetService<IMigrator>().MigrateAsync("20261223135502_AddInitialDocumentExemptionRuns", Ct);
        var today = DateTime.UtcNow.Date;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO [DocumentVersions] ([Kind], [Version], [Body], [Changes], [PublishedAt], [EffectiveAt], [RequiresAction])
            VALUES (N'Terms', 1, N'本文', N'初版', {today.AddDays(-1)}, {today.AddDays(1)}, 1),
                   (N'Terms', 2, N'未公開', N'改訂', {today.AddDays(2)}, {today.AddDays(3)}, 1);
            """, Ct);
        await db.Database.MigrateAsync(Ct);
        await using var host = new ApiHost(db.Database.GetConnectionString());
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new("Bearer", host.SignInWithoutAppClaims("unbound"));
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

    /// <summary>登録済みの Markdown だけを公開日時以降に返し、欠落や差し替え時は 503 にする。</summary>
    [SqlServerFact]
    public async Task SqlServerServesOnlyTheRegisteredMarkdown()
    {
        const string approved = "## 利用規約\n\n承認済みの本文。\n";
        string? blobBody = null;
        var blob = new Mock<BlobClient>(MockBehavior.Strict);
        blob.Setup(b => b.DownloadStreamingAsync(It.IsAny<BlobDownloadOptions>(), It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                if (blobBody is null)
                    throw new RequestFailedException(404, "BlobNotFound");
                var bytes = Encoding.UTF8.GetBytes(blobBody);
                return Task.FromResult(Response.FromValue(BlobsModelFactory.BlobDownloadStreamingResult(
                    new MemoryStream(bytes), BlobsModelFactory.BlobDownloadDetails(contentLength: bytes.Length)),
                    Mock.Of<Response>()));
            });
        var container = new Mock<BlobContainerClient>(MockBehavior.Strict);
        container.Setup(c => c.GetBlobClient("terms/v1.md")).Returns(blob.Object);
        var storage = new DocumentMarkdownStorage(container.Object);

        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var today = DateTime.UtcNow.Date;
        var first = new DocumentVersion
        {
            Kind = "Terms", Version = 1, Changes = "初版", RequiresAction = true,
            PublishedAt = today.AddDays(-1), EffectiveAt = today.AddDays(1)
        };
        await Assert.ThrowsAsync<RequestFailedException>(() => RegisterDocumentCommand.RegisterAsync(db, storage, first, Ct));
        Assert.False(await db.DocumentVersions.AnyAsync(Ct));
        blobBody = approved;
        await RegisterDocumentCommand.RegisterAsync(db, storage, first, Ct);
        var saved = await db.DocumentVersions.AsNoTracking().SingleAsync(Ct);
        Assert.Null(saved.Body);
        Assert.NotNull(saved.MarkdownSha256);

        db.DocumentVersions.Add(new DocumentVersion
        {
            Kind = "Terms", Version = 2, Changes = "新版", RequiresAction = true,
            PublishedAt = today.AddDays(2), EffectiveAt = today.AddDays(3), MarkdownSha256 = saved.MarkdownSha256
        });
        await db.SaveChangesAsync(Ct);

        await using var host = new ApiHost(db.Database.GetConnectionString()) { MarkdownStorage = storage };
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new("Bearer", host.SignInWithoutAppClaims("unbound"));

        using var response = await client.GetAsync(Terms + "1", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(approved, (await response.Content.ReadFromJsonAsync<DocumentVersionDto>(Ct))!.Body);

        using var future = await client.GetAsync(Terms + "2", Ct);
        Assert.Equal(HttpStatusCode.NotFound, future.StatusCode);

        foreach (var unavailableBody in new[] { "差し替えた本文", null })
        {
            blobBody = unavailableBody;
            using var unavailable = await client.GetAsync(Terms + "1", Ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
            Assert.True(unavailable.Headers.CacheControl?.NoStore);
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
