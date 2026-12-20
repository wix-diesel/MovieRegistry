using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using UserManager.API.Application.DTOs;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;
using ApiHost = UserManager.Tests.Firebase.AdminUsersHttpTests.ApiHost;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

/// <summary>本人の文書対応状況を HTTP 経由で検証する。</summary>
[Collection("Firebase Admin environment")]
public sealed class UserDocumentStatusHttpTests
{
    private const string Route = "/api/v1/users/me/documents";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>未認証の要求は照会できず、応答を保存しない。</summary>
    [Fact]
    public async Task AnonymousRequestIsRejectedWithoutCaching()
    {
        await using var host = new ApiHost(null);
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        using var response = await client.GetAsync(Route, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    /// <summary>両文書の判定、最終操作、免除、今後の施行と未対応期間の変更点を返す。</summary>
    [SqlServerFact]
    public async Task SqlServerReturnsRequiredActionsAndEffectiveChangesForCurrentUser()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var actor = await host.SeedAsync(db, "documents-reader", AppRoles.User);
        var other = await host.SeedAsync(db, "other-documents-reader", AppRoles.User);
        var clock = db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]");
        var start = await clock.SingleAsync(Ct);
        var today = DateTime.SpecifyKind(start.Date, DateTimeKind.Utc);
        var actedAt = today.AddDays(-4);
        var nextEffectiveAt = today.AddDays(2);
        db.DocumentVersions.AddRange(
            Version("Terms", 1, today.AddDays(-6)),
            Version("Terms", 2, today.AddDays(-5)),
            Version("Privacy", 1, today.AddDays(-6)),
            Version("Privacy", 2, today.AddDays(-3)),
            Version("Privacy", 3, today.AddDays(-2), cancelledAt: today.AddDays(-3)),
            Version("Privacy", 4, today.AddDays(-1), requiresAction: false),
            Version("Privacy", 5, today.AddDays(1), cancelledAt: today),
            Version("Terms", 3, nextEffectiveAt),
            Version("Privacy", 6, today.AddDays(3)));
        await db.SaveChangesAsync(Ct);
        db.DocumentActions.AddRange(
            new DocumentAction { UserId = actor.Id, Kind = "Terms", Version = 1, Action = "Agree",
                ActedAt = actedAt.AddDays(-1), Source = "Registration" },
            new DocumentAction { UserId = actor.Id, Kind = "Terms", Version = 2, Action = "Agree",
                ActedAt = actedAt, Source = "Update" },
            new DocumentAction { UserId = other.Id, Kind = "Privacy", Version = 4, Action = "Acknowledge",
                ActedAt = today.AddDays(-1), Source = "Update" });
        db.InitialDocumentExemptions.Add(new InitialDocumentExemption { UserId = actor.Id, Kind = "Privacy" });
        await db.SaveChangesAsync(Ct);

        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new("Bearer", host.SignInWithoutAppClaims(actor.Uid));
        using var response = await client.GetAsync(Route, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var result = Assert.IsType<UserDocumentStatusDto>(await response.Content.ReadFromJsonAsync<UserDocumentStatusDto>(Ct));
        Assert.InRange(result.ServerTime, start, await clock.SingleAsync(Ct));
        Assert.Equal(DateTimeKind.Utc, result.ServerTime.Kind);
        Assert.Equal(nextEffectiveAt, result.NextEffectiveAt);
        Assert.Equal(DateTimeKind.Utc, result.NextEffectiveAt!.Value.Kind);
        Assert.Equal(new RequiredDocumentActionDto("Privacy", 4, "Acknowledge"), Assert.Single(result.RequiredActions));
        Assert.Collection(result.Documents, terms =>
        {
            Assert.Equal(("Terms", "NotRequired", 2), (terms.Kind, terms.Status, terms.CurrentVersion));
            Assert.Equal(new LastDocumentActionDto(2, "Agree", actedAt), terms.LastAction);
            Assert.Equal(DateTimeKind.Utc, terms.LastAction!.ActedAt.Kind);
            Assert.Null(terms.InitialExemptionVersion);
            Assert.Empty(terms.Changes);
        }, privacy =>
        {
            Assert.Equal(("Privacy", "Required", 4), (privacy.Kind, privacy.Status, privacy.CurrentVersion));
            Assert.Null(privacy.LastAction);
            Assert.Equal(1, privacy.InitialExemptionVersion);
            Assert.Equal([new DocumentChangeDto(2, "変更点2"), new DocumentChangeDto(4, "変更点4")], privacy.Changes);
        });
    }

    /// <summary>クエリやアプリクレームの ID で本人を差し替えられず、別発行者と失効済みの紐付けを拒否する。</summary>
    [SqlServerFact]
    public async Task SqlServerResolvesOnlyActiveIssuerAndUidBinding()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var actor = await host.SeedAsync(db, "documents-owner", AppRoles.User);
        var other = await host.SeedAsync(db, "documents-other", AppRoles.User);
        var wrongIssuer = await host.SeedAsync(db, "documents-other-issuer", AppRoles.User);
        var today = DateTime.UtcNow.Date;
        db.DocumentVersions.AddRange(Version("Terms", 1, today.AddDays(-1)), Version("Privacy", 1, today.AddDays(-1)));
        var binding = await db.UserIdentities.SingleAsync(i => i.UserId == wrongIssuer.Id, Ct);
        binding.Issuer = "https://securetoken.google.com/other-firebase-project";
        await db.SaveChangesAsync(Ct);
        db.InitialDocumentExemptions.Add(new InitialDocumentExemption { UserId = other.Id, Kind = "Terms" });
        await db.SaveChangesAsync(Ct);

        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new("Bearer", host.SignToken(actor with { Id = other.Id }, AppRoles.User, 2));
        using var response = await client.GetAsync($"{Route}?userId={other.Id}&uid={other.Uid}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var result = Assert.IsType<UserDocumentStatusDto>(await response.Content.ReadFromJsonAsync<UserDocumentStatusDto>(Ct));
        Assert.Null(result.NextEffectiveAt);
        Assert.Equal([new RequiredDocumentActionDto("Terms", 1, "Agree"),
            new RequiredDocumentActionDto("Privacy", 1, "Acknowledge")], result.RequiredActions);
        Assert.All(result.Documents, document =>
        {
            Assert.Equal("Required", document.Status);
            Assert.Null(document.InitialExemptionVersion);
            Assert.Null(document.LastAction);
        });

        client.DefaultRequestHeaders.Authorization = new("Bearer", other.Token);
        using var exemptResponse = await client.GetAsync(Route, Ct);
        Assert.Equal(HttpStatusCode.OK, exemptResponse.StatusCode);
        var exempt = Assert.IsType<UserDocumentStatusDto>(await exemptResponse.Content.ReadFromJsonAsync<UserDocumentStatusDto>(Ct));
        var exemptTerms = Assert.Single(exempt.Documents, document => document.Kind == "Terms");
        Assert.Equal("NotRequired", exemptTerms.Status);
        Assert.Null(exemptTerms.LastAction);
        Assert.Equal(1, exemptTerms.InitialExemptionVersion);
        Assert.Empty(exemptTerms.Changes);

        var active = await db.UserIdentities.SingleAsync(i => i.UserId == actor.Id, Ct);
        active.RevokedAt = today;
        await db.SaveChangesAsync(Ct);
        foreach (var token in new[] { actor.Token, wrongIssuer.Token, host.SignInWithoutAppClaims("unbound") })
        {
            client.DefaultRequestHeaders.Authorization = new("Bearer", token);
            using var missing = await client.GetAsync(Route, Ct);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.True(missing.Headers.CacheControl?.NoStore);
        }
    }

    /// <summary>現行版が欠けている場合や DB の読み取りに失敗した場合は 503 を返す。</summary>
    [SqlServerFact]
    public async Task SqlServerMissingCurrentVersionAndReadFailuresAreUnavailable()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = new ApiHost(db.Database.GetConnectionString());
        var actor = await host.SeedAsync(db, "documents-unavailable", AppRoles.User);
        var past = DateTime.UtcNow.Date.AddDays(-1);
        db.DocumentVersions.Add(Version("Terms", 1, past));
        await db.SaveChangesAsync(Ct);
        using var client = host.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new("Bearer", actor.Token);
        await AssertUnavailableAsync(client);

        db.DocumentVersions.Add(Version("Privacy", 1, past));
        await db.SaveChangesAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("EXEC sp_rename N'dbo.DocumentActions', N'UnavailableActions';", Ct);
        await AssertUnavailableAsync(client);
        await db.Database.ExecuteSqlRawAsync("EXEC sp_rename N'dbo.UserIdentities', N'UnavailableIdentities';", Ct);
        await AssertUnavailableAsync(client);
    }

    private static async Task AssertUnavailableAsync(HttpClient client)
    {
        using var response = await client.GetAsync(Route, Ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    private static DocumentVersion Version(string kind, int version, DateTime effectiveAt, bool requiresAction = true,
        DateTime? cancelledAt = null) =>
        new()
        {
            Kind = kind, Version = version, Body = "本文", Changes = $"変更点{version}", RequiresAction = requiresAction,
            PublishedAt = cancelledAt ?? effectiveAt, EffectiveAt = effectiveAt, CancelledAt = cancelledAt
        };
}
