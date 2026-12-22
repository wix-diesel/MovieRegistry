using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MovieCollector.Shared.Authorization;
using UserManager.API.Domain.Entities;
using static MovieCollector.Shared.Authorization.AuthorizationCheckContract;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

public sealed partial class CurrentAuthorizationHttpTests
{
    /// <summary>照会には許可済みの M2M caller と正しい audience・permission が必要。</summary>
    [Theory]
    [InlineData("caller", HttpStatusCode.Forbidden)]
    [InlineData("permission", HttpStatusCode.Forbidden)]
    [InlineData("audience", HttpStatusCode.Unauthorized)]
    [InlineData("firebase", HttpStatusCode.Unauthorized)]
    public async Task DocumentCheckRejectsInvalidServiceIdentity(string scenario, HttpStatusCode expected)
    {
        await using var host = await TestHost.StartAsync(internalAuthorization: true);
        var firebase = host.Token(AppRoles.Admin);
        var caller = scenario switch
        {
            "caller" => ServiceToken(Cli),
            "permission" => ServiceToken(Collector, permission: ApplicationPermissions.ClaimsReconcile),
            "audience" => ServiceToken(Register, audience: "other-audience"),
            _ => firebase
        };
        using var response = await SendAsync(host, CheckDocumentsPath, caller, new { userToken = firebase });
        Assert.Equal(expected, response.StatusCode);
        Assert.Empty(host.Firebase.Requests);
    }

    /// <summary>本人 ID だけの要求や本人 ID を追加した要求を拒否し、本文を応答に出さない。</summary>
    [Fact]
    public async Task DocumentCheckRejectsSuppliedUserIds()
    {
        await using var host = await TestHost.StartAsync(internalAuthorization: true);
        var firebase = host.Token(AppRoles.Admin);
        var caller = ServiceToken(Collector);
        using var missing = await SendAsync(host, CheckDocumentsPath, caller, new { });
        using var idOnly = await SendAsync(host, CheckDocumentsPath, caller, new { userId = host.UserId });
        using var extra = await SendAsync(host, CheckDocumentsPath, caller, new { userToken = firebase, userId = host.UserId });
        foreach (var response in new[] { missing, idOnly, extra })
        {
            await AssertDocumentProblemAsync(response, HttpStatusCode.BadRequest, "invalid_input");
            Assert.DoesNotContain(firebase, await response.Content.ReadAsStringAsync(Ct));
        }
        Assert.Empty(host.Firebase.Requests);
    }

    /// <summary>転送トークンを独立に検証し、無効・失効・停止・本人不一致の状態を区別する。</summary>
    [Theory]
    [InlineData("wrong-signature", HttpStatusCode.Unauthorized, InvalidUserToken)]
    [InlineData("wrong-project", HttpStatusCode.Unauthorized, InvalidUserToken)]
    [InlineData("revoked", HttpStatusCode.Unauthorized, InvalidUserToken)]
    [InlineData("mismatched-user", HttpStatusCode.Forbidden, Denied)]
    [InlineData("suspended", HttpStatusCode.Forbidden, Denied)]
    [InlineData("disabled", HttpStatusCode.Forbidden, Denied)]
    public async Task DocumentCheckRejectsInvalidOrInactiveUser(string scenario, HttpStatusCode expected, string code)
    {
        await using var host = await TestHost.StartAsync(internalAuthorization: true);
        var firebase = host.Firebase.Token(scenario, scenario == "mismatched-user" ? Guid.NewGuid() : host.UserId, AppRoles.Admin, 2);
        if (scenario == "revoked")
            host.Firebase.ValidSince = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (scenario == "suspended")
            await host.ChangeAsync((_, user, _, _) => user.Status = UserStatuses.Suspended);
        if (scenario == "disabled")
            host.Firebase.Disabled = true;

        using var response = await SendAsync(host, CheckDocumentsPath, ServiceToken(Register), new { userToken = firebase });
        await AssertDocumentProblemAsync(response, expected, code);
    }

    /// <summary>署名鍵・Firebase・現在のユーザー状態を確認できない場合は、許可を返さない。</summary>
    [Theory]
    [InlineData("keys")]
    [InlineData("firebase")]
    [InlineData("database")]
    public async Task DocumentCheckFailsClosedWhenUserVerificationIsUnavailable(string dependency)
    {
        await using var host = await TestHost.StartAsync(internalAuthorization: true, databaseUnavailable: dependency == "database");
        host.Firebase.SigningKeysUnavailable = dependency == "keys";
        if (dependency == "firebase")
            host.Firebase.ErrorStatus = 503;

        using var response = await SendAsync(host, CheckDocumentsPath, ServiceToken(Collector),
            new { userToken = host.Token(AppRoles.Admin) });
        await AssertDocumentProblemAsync(response, HttpStatusCode.ServiceUnavailable, DocumentsUnavailable);
    }

    /// <summary>両 caller で同じトークンを使い、文書の対応と改定を毎回 SQL Server 上で判定する。</summary>
    [SqlServerFact]
    public async Task DocumentCheckSqlServerEvaluatesBothDocumentsOnEveryRequest()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = await TestHost.StartAsync(AppRoles.User, connection: db.Database.GetConnectionString(),
            internalAuthorization: true);
        var past = DateTime.UtcNow.Date.AddDays(-7);
        db.DocumentVersions.AddRange(DocumentFixture("Terms", 1, past), DocumentFixture("Privacy", 1, past));
        await db.SaveChangesAsync(Ct);
        var firebase = host.Token(AppRoles.User);

        await AssertDecisionAsync(Collector, false, DocumentActionRequired);
        db.InitialDocumentExemptions.Add(new InitialDocumentExemption { UserId = host.UserId, Kind = "Terms" });
        await db.SaveChangesAsync(Ct);
        await AssertDecisionAsync(Register, false, DocumentActionRequired);
        db.DocumentActions.Add(new DocumentAction
        {
            UserId = host.UserId, Kind = "Privacy", Version = 1, Action = "Acknowledge", ActedAt = past.AddDays(1), Source = "Update"
        });
        await db.SaveChangesAsync(Ct);
        await AssertDecisionAsync(Register, true, Allowed);
        await AssertDecisionAsync(Collector, true, Allowed);
        db.DocumentVersions.Add(DocumentFixture("Terms", 2, past.AddDays(2)));
        await db.SaveChangesAsync(Ct);
        await AssertDecisionAsync(Collector, false, DocumentActionRequired);

        async Task AssertDecisionAsync(string caller, bool allowed, string reason)
        {
            var previousLookups = host.FirebaseLookups;
            using var response = await SendAsync(host, CheckDocumentsPath, ServiceToken(caller), new { userToken = firebase });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(host.FirebaseLookups > previousLookups);
            Assert.True(response.Headers.CacheControl?.NoStore);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            Assert.Equal(2, body.EnumerateObject().Count());
            Assert.Equal(allowed, body.GetProperty("allowed").GetBoolean());
            Assert.Equal(reason, body.GetProperty("reason").GetString());
        }
    }

    /// <summary>片方の現行版が欠けている場合も、文書の DB 読み取りが失敗した場合も 503 を返す。</summary>
    [SqlServerFact]
    public async Task DocumentCheckSqlServerFailsClosedOnMissingVersionOrReadError()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = await TestHost.StartAsync(connection: db.Database.GetConnectionString(), internalAuthorization: true);
        var past = DateTime.UtcNow.Date.AddDays(-1);
        db.DocumentVersions.Add(DocumentFixture("Terms", 1, past));
        await db.SaveChangesAsync(Ct);
        var body = new { userToken = host.Token(AppRoles.Admin) };
        var collector = ServiceToken(Collector);
        using var missing = await SendAsync(host, CheckDocumentsPath, collector, body);
        await AssertDocumentProblemAsync(missing, HttpStatusCode.ServiceUnavailable, DocumentsUnavailable);

        db.DocumentVersions.Add(DocumentFixture("Privacy", 1, past));
        await db.SaveChangesAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("EXEC sp_rename N'dbo.DocumentActions', N'UnavailableActions';", Ct);
        using var databaseError = await SendAsync(host, CheckDocumentsPath, collector, body);
        await AssertDocumentProblemAsync(databaseError, HttpStatusCode.ServiceUnavailable, DocumentsUnavailable);
    }

    /// <summary>対話中の全操作で文書対応の要否と障害を区別し、受付済みタスクの実行権を維持する。</summary>
    [SqlServerFact]
    public async Task InternalCheckSqlServerAppliesDocumentsOnlyToInteractiveActions()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        await using var host = await TestHost.StartAsync(AppRoles.Writer, connection: db.Database.GetConnectionString(),
            internalAuthorization: true, documentEnforcement: true);
        var past = DateTime.UtcNow.Date.AddDays(-7);
        db.DocumentVersions.AddRange(DocumentFixture("Terms", 1, past), DocumentFixture("Privacy", 1, past));
        db.InitialDocumentExemptions.AddRange(
            new InitialDocumentExemption { UserId = host.UserId, Kind = "Terms" },
            new InitialDocumentExemption { UserId = host.UserId, Kind = "Privacy" });
        await db.SaveChangesAsync(Ct);

        using var collector = CreateCaller(host.CreateHandler, ServiceToken(Collector));
        using var register = CreateCaller(host.CreateHandler, ServiceToken(Register));
        var catalogClient = collector.GetRequiredService<UserAuthorizationClient>();
        var importClient = register.GetRequiredService<UserAuthorizationClient>();
        var firebase = host.Token(AppRoles.Writer);
        var taskId = Guid.NewGuid();
        (UserAuthorizationClient Client, string Action)[] actions =
            [(catalogClient, CatalogWrite), (catalogClient, PersonalBulk), (importClient, ImportSubmit)];

        foreach (var (client, action) in actions)
        {
            var result = await client.CheckAsync(firebase, action, Ct);
            Assert.Equal(AuthorizationCheckStatus.Allowed, result.Status);
            Assert.Equal(2, result.Decision!.CurrentVersion);
        }
        Assert.Equal(AuthorizationCheckStatus.Allowed, (await importClient.CheckTaskAsync(taskId, host.UserId, 2, Ct)).Status);

        db.DocumentVersions.Add(DocumentFixture("Terms", 2, past.AddDays(1)));
        await db.SaveChangesAsync(Ct);
        foreach (var (client, action) in actions)
        {
            var result = await client.CheckAsync(firebase, action, Ct);
            Assert.Equal(AuthorizationCheckStatus.Forbidden, result.Status);
            var decision = Assert.IsType<AuthorizationCheckDecision>(result.Decision);
            Assert.False(decision.Allowed);
            Assert.Equal(DocumentActionRequired, decision.Reason);
            Assert.Null(decision.CurrentVersion);
            Assert.NotEqual(Guid.Empty, decision.DecisionId);
        }
        Assert.Equal(AuthorizationCheckStatus.Allowed, (await importClient.CheckTaskAsync(taskId, host.UserId, 2, Ct)).Status);

        db.DocumentActions.Add(new DocumentAction
        {
            UserId = host.UserId, Kind = "Terms", Version = 2, Action = "Agree", ActedAt = past.AddDays(2), Source = "Update"
        });
        await db.SaveChangesAsync(Ct);
        foreach (var (client, action) in actions)
            Assert.Equal(AuthorizationCheckStatus.Allowed, (await client.CheckAsync(firebase, action, Ct)).Status);

        await db.Database.ExecuteSqlRawAsync("EXEC sp_rename N'dbo.DocumentActions', N'UnavailableActions';", Ct);
        foreach (var (client, action) in actions)
        {
            var result = await client.CheckAsync(firebase, action, Ct);
            Assert.Equal(AuthorizationCheckStatus.Unavailable, result.Status);
            Assert.Equal(DocumentsUnavailable, result.ProblemCode);
            Assert.Null(result.Decision);
        }
        using var response = await SendAsync(host, "check", ServiceToken(Collector), new { userToken = firebase, action = CatalogWrite });
        await AssertDocumentProblemAsync(response, HttpStatusCode.ServiceUnavailable, DocumentsUnavailable);
        Assert.Equal(AuthorizationCheckStatus.Allowed, (await importClient.CheckTaskAsync(taskId, host.UserId, 2, Ct)).Status);
    }

    private static async Task AssertDocumentProblemAsync(HttpResponseMessage response, HttpStatusCode expected, string code)
    {
        Assert.Equal(expected, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(code, result.GetProperty("code").GetString());
        if (expected == HttpStatusCode.ServiceUnavailable)
            Assert.Equal(TimeSpan.FromSeconds(60), response.Headers.RetryAfter?.Delta);
    }

    private static DocumentVersion DocumentFixture(string kind, int version, DateTime effectiveAt) => new()
    {
        Kind = kind, Version = version, PublishedAt = effectiveAt, EffectiveAt = effectiveAt,
        Body = "文書本文", Changes = "変更点", RequiresAction = true
    };
}
