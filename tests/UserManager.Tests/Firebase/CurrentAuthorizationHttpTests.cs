using System.Data;
using System.Data.Common;
using System.Linq.Expressions;
using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UserManager.API.Application.Errors;
using UserManager.API.Application.Interfaces;
using UserManager.API.Application.Services;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructure.Authorization;
using UserManager.API.Infrastructures.Repository;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests.Firebase;

/// <summary>署名済み JWT、実際の認可パイプライン、Firebase SDK の偽装 HTTP 応答で最新認可を検証する。</summary>
[Collection("Firebase Admin environment")]
public sealed partial class CurrentAuthorizationHttpTests
{
    private const string Issuer = "https://securetoken.google.com/" + CredentialFile.Project;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>最新権限の各ポリシーが要求するロール階層を検証する。</summary>
    [Theory]
    [InlineData(AppRoles.User, false, false)]
    [InlineData(AppRoles.Writer, true, false)]
    [InlineData(AppRoles.Admin, true, true)]
    public async Task PoliciesEnforceRoleHierarchy(string role, bool writer, bool admin)
    {
        await using var host = await TestHost.StartAsync(role);
        var token = host.Token(role);
        await host.ExpectAsync("/signed-in", token, HttpStatusCode.OK);
        await host.ExpectAsync("/reader", token, HttpStatusCode.OK);
        Assert.Equal(0, host.FirebaseLookups);
        await host.ExpectAsync("/current", token, HttpStatusCode.OK);
        await host.ExpectAsync("/writer", token, writer ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
        await host.ExpectAsync("/admin", token, admin ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
        Assert.True(host.FirebaseLookups > 0);
    }

    /// <summary>アプリクレームが欠落している場合はサインインのみを許可する。</summary>
    [Theory]
    [InlineData("all")]
    [InlineData("role")]
    [InlineData("id")]
    [InlineData("version")]
    public async Task MissingClaimsOnlyAllowSignedIn(string missing)
    {
        await using var host = await TestHost.StartAsync();
        var token = missing == "all" ? host.Firebase.Token() : host.Firebase.Token(
            appUserId: missing == "id" ? null : host.UserId,
            role: missing == "role" ? null : AppRoles.Admin,
            version: missing == "version" ? null : 2);
        await host.ExpectAsync("/signed-in", token, HttpStatusCode.OK);
        foreach (var path in new[] { "/reader", "/current", "/writer", "/admin" })
            await host.ExpectAsync(path, token, HttpStatusCode.Forbidden);
        Assert.Equal(0, host.FirebaseLookups);
    }

    /// <summary>不正な署名、別プロジェクトと認証なしを拒否する。</summary>
    [Theory]
    [InlineData("wrong-signature")]
    [InlineData("wrong-project")]
    [InlineData("unsigned")]
    [InlineData("missing")]
    public async Task InvalidAuthenticationIsRejectedBeforeLookup(string kind)
    {
        await using var host = await TestHost.StartAsync();
        var token = kind == "missing" ? null : host.Firebase.Token(kind, host.UserId, AppRoles.Admin, 2);
        await host.ExpectAsync("/signed-in", token, HttpStatusCode.Unauthorized);
        await host.ExpectAsync("/admin", token, HttpStatusCode.Unauthorized);
        Assert.Equal(0, host.FirebaseLookups);
    }

    /// <summary>DB の各拒否条件を独立に確認し、JWT のみの同じ閲覧は許可されることを確認する。</summary>
    [Theory]
    [InlineData("old-admin", "/admin")]
    [InlineData("old-writer", "/writer")]
    [InlineData("before-promotion", "/writer")]
    [InlineData("before-promotion", "/current")]
    [InlineData("old-uid", "/admin")]
    [InlineData("uid-case", "/admin")]
    [InlineData("other-user", "/admin")]
    [InlineData("stale-version", "/admin")]
    [InlineData("unsynced-version", "/admin")]
    [InlineData("unset-version", "/admin")]
    [InlineData("unknown-sync", "/admin")]
    [InlineData("pending-actions", "/admin")]
    [InlineData("missing-sync", "/admin")]
    [InlineData("suspended", "/admin")]
    [InlineData("deleted", "/admin")]
    public async Task CurrentPoliciesDenyStaleOrInactiveDatabaseState(string scenario, string path)
    {
        var role = scenario switch
        {
            "old-admin" or "old-writer" => AppRoles.User,
            "before-promotion" => AppRoles.Writer,
            _ => AppRoles.Admin
        };
        await using var host = await TestHost.StartAsync(role);
        var tokenRole = scenario switch
        {
            "old-writer" => AppRoles.Writer,
            "before-promotion" => AppRoles.User,
            _ => AppRoles.Admin
        };
        await host.ChangeAsync((db, user, binding, sync) =>
        {
            switch (scenario)
            {
                case "old-uid":
                    binding.RevokedAt = DateTime.UtcNow;
                    db.UserIdentities.Add(new UserIdentity { UserId = user.UserId, Issuer = Issuer, ExternalUserId = "replacement-uid" });
                    break;
                case "unsynced-version": sync.SyncedVersion = 1; break;
                case "unset-version": sync.SyncedVersion = null; break;
                case "unknown-sync": sync.Status = ClaimsSyncStatuses.Unknown; break;
                case "pending-actions": sync.PendingActions = ClaimsSyncActions.Revoke; break;
                case "missing-sync": db.ClaimsSyncStates.Remove(sync); break;
                case "suspended": user.Status = UserStatuses.Suspended; break;
                case "deleted": user.Status = UserStatuses.Deleted; break;
            }
        });
        var token = host.Firebase.Token(appUserId: scenario == "other-user" ? Guid.NewGuid() : host.UserId,
            role: tokenRole, version: scenario == "stale-version" ? 1 : 2,
            uid: scenario == "uid-case" ? SdkFixture.Uid.ToUpperInvariant() : SdkFixture.Uid);
        await host.ExpectAsync(path, token, HttpStatusCode.Forbidden);
        await host.ExpectAsync("/reader", token, HttpStatusCode.OK);
        Assert.Equal(0, host.FirebaseLookups);
    }

    /// <summary>セッション基準には auth_time を使用し、基準時刻以降の再認証を許可する。</summary>
    [Fact]
    public async Task SessionThresholdUsesAuthenticationTime()
    {
        await using var host = await TestHost.StartAsync();
        var threshold = DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeSeconds();
        await host.ChangeAsync((_, user, _, _) => user.SessionValidAfter = DateTimeOffset.FromUnixTimeSeconds(threshold).UtcDateTime);
        var stale = host.Firebase.Token(appUserId: host.UserId, role: AppRoles.Admin, version: 2, authTime: threshold - 1);
        var fresh = host.Firebase.Token(appUserId: host.UserId, role: AppRoles.Admin, version: 2, authTime: threshold);
        await host.ExpectAsync("/current", stale, HttpStatusCode.Unauthorized);
        await host.ExpectAsync("/reader", stale, HttpStatusCode.OK);
        Assert.Equal(0, host.FirebaseLookups);
        await host.ExpectAsync("/current", fresh, HttpStatusCode.OK);
    }

    /// <summary>成功した同じ JWT でも、Firebase の停止・失効・障害を次回照合で検知する。</summary>
    [Theory]
    [InlineData("disabled", HttpStatusCode.Forbidden)]
    [InlineData("revoked", HttpStatusCode.Unauthorized)]
    [InlineData("credentials", HttpStatusCode.ServiceUnavailable)]
    [InlineData("outage", HttpStatusCode.ServiceUnavailable)]
    public async Task FirebaseStateIsCheckedOnEveryRequest(string scenario, HttpStatusCode status)
    {
        await using var host = await TestHost.StartAsync();
        var token = host.Token(AppRoles.Admin);
        await host.ExpectAsync("/admin", token, HttpStatusCode.OK);
        var previousLookups = host.FirebaseLookups;
        switch (scenario)
        {
            case "disabled": host.Firebase.Disabled = true; break;
            case "revoked": host.Firebase.ValidSince = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); break;
            case "credentials": host.Firebase.ErrorStatus = 403; host.Firebase.ErrorMessage = "PERMISSION_DENIED"; break;
            case "outage": host.Firebase.ErrorStatus = 503; break;
        }
        await host.ExpectAsync("/admin", token, status);
        Assert.True(host.FirebaseLookups > previousLookups);
        previousLookups = host.FirebaseLookups;
        await host.ExpectAsync("/reader", token, HttpStatusCode.OK);
        Assert.Equal(previousLookups, host.FirebaseLookups);
    }

    /// <summary>DB 照合不能は最新権限すべてで 503 になり、通常閲覧は継続する。</summary>
    [Fact]
    public async Task DatabaseFailureDoesNotFallBackToJwt()
    {
        await using var host = await TestHost.StartAsync(databaseUnavailable: true);
        var token = host.Token(AppRoles.Admin);
        foreach (var path in new[] { "/current", "/writer", "/admin" })
            await host.ExpectAsync(path, token, HttpStatusCode.ServiceUnavailable);
        await host.ExpectAsync("/reader", token, HttpStatusCode.OK);
        Assert.Equal(0, host.FirebaseLookups);
    }

    /// <summary>成功した同じ JWT を再送しても確定済みの降格を読み直す。</summary>
    [Fact]
    public async Task SuccessfulDatabaseDecisionIsNotCached()
    {
        await using var host = await TestHost.StartAsync();
        var token = host.Token(AppRoles.Admin);
        await host.ExpectAsync("/admin", token, HttpStatusCode.OK);
        await host.ChangeAsync((_, user, _, _) => user.Role = AppRoles.Writer);
        var previousLookups = host.FirebaseLookups;
        await host.ExpectAsync("/admin", token, HttpStatusCode.Forbidden);
        Assert.Equal(previousLookups, host.FirebaseLookups);
    }

    /// <summary>失効照会の途中で降格した実行者は管理変更も成功監査も確定できない。</summary>
    [SqlServerFact]
    public async Task AdminCommitRechecksAfterConcurrentDemotion()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var sql = database.Open();
        await using var host = await TestHost.StartAsync(connection: sql.Database.GetConnectionString());
        host.Firebase.BeforeLookup = async () =>
        {
            if (host.FirebaseLookups != 3) return;
            await using var other = database.Open();
            await other.Users.ExecuteUpdateAsync(update => update.SetProperty(user => user.Role, AppRoles.Writer), Ct);
        };

        await host.ExpectAsync("/admin-change", host.Token(AppRoles.Admin), HttpStatusCode.Forbidden, HttpMethod.Post);
        var stored = await sql.Users.SingleAsync(Ct);
        Assert.Equal(AppRoles.Writer, stored.Role);
        Assert.Equal("Fixture", stored.UserName);
        Assert.False(await sql.UserAuditLogs.AnyAsync(Ct));
    }

    /// <summary>管理者再確認で得た読み取りロックは業務変更と成功監査の確定まで維持される。</summary>
    [SqlServerFact]
    public async Task AdminCommitHoldsAuthorizationLocksUntilCommit()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var sql = database.Open();
        var observer = new TransactionReadObserver();
        await using var host = await TestHost.StartAsync(connection: sql.Database.GetConnectionString(), interceptor: observer);
        observer.OnAdminRecheck = async () =>
        {
            await using var other = database.Open();
            var blocked = await Assert.ThrowsAsync<SqlException>(async () => await other.Database.ExecuteSqlRawAsync(
                "SET LOCK_TIMEOUT 300; UPDATE Users SET Role = N'Writer';", Ct));
            Assert.Equal(1222, blocked.Number);
        };

        await host.ExpectAsync("/admin-change", host.Token(AppRoles.Admin), HttpStatusCode.NoContent, HttpMethod.Post);
        Assert.Equal(1, observer.Rechecks);
        Assert.Equal("Updated", (await sql.Users.SingleAsync(Ct)).UserName);
        Assert.True(await sql.UserAuditLogs.AnyAsync(audit => audit.IsOperationReceipt, Ct));
    }

    private sealed class TestHost(WebApplication app, HttpClient client, SdkFixture firebase, Guid userId) : IAsyncDisposable
    {
        internal Guid UserId { get; } = userId;
        internal SdkFixture Firebase { get; } = firebase;
        internal int FirebaseLookups => Firebase.Requests.Count(request => request.Url.EndsWith("accounts:lookup", StringComparison.Ordinal));

        internal static async Task<TestHost> StartAsync(string role = AppRoles.Admin, string? connection = null,
            DbCommandInterceptor? interceptor = null, bool databaseUnavailable = false, bool? internalAuthorization = null,
            bool friends = false, bool documentEnforcement = false)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Firebase:ProjectId"] = CredentialFile.Project });
            if (documentEnforcement)
                builder.Configuration["Documents:EnforcementEnabled"] = "true";
            if (friends)
            {
                builder.Configuration["Friends:Enabled"] = "true";
                builder.Configuration["Friends:CatalogClientId"] = Collector;
            }
            if (internalAuthorization is { } enabled)
                ConfigureInternalAuthorization(builder, enabled);
            var firebase = new SdkFixture();
            var userId = Guid.NewGuid();
            builder.Services.AddSingleton<IFirebaseUserAdmin>(firebase.Admin);
            builder.Services.AddFirebaseCurrentAuthorization(builder.Configuration);
            builder.Services.AddHttpClient("FirebaseSigningKeys").ConfigurePrimaryHttpMessageHandler(firebase.CreateTransport);
            builder.Services.AddDbContext<UserDbContext>(options =>
            {
                if (connection is null)
                {
                    options.UseInMemoryDatabase(userId.ToString());
                    if (friends)
                        options.ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning));
                }
                else
                    options.UseSqlServer(connection);
                if (databaseUnavailable)
                    options.AddInterceptors(new DatabaseFault());
                if (interceptor is not null)
                    options.AddInterceptors(interceptor);
            });
            UserManager.API.Program.AddLegacySqlTestServices(builder.Services);
            builder.Services.AddScoped<IUserManagementUnitOfWork, UserManagementUnitOfWork>();
            builder.Services.AddScoped<UserManagementUnitOfWork>();
            builder.Services.AddScoped<IUserIdentityRepository, UserIdentityRepository>();
            builder.Services.AddScoped<DocumentStatusService>();
            UserManager.API.Program.AddFriendServices(builder.Services);
            var app = builder.Build();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseRateLimiter();
            if (internalAuthorization.HasValue)
                app.MapControllers();
            app.MapGet("/signed-in", () => Results.Ok()).RequireAuthorization(FirebaseHumanDefaults.SignedInPolicy);
            app.MapGet("/reader", () => Results.Ok()).RequireAuthorization(FirebaseHumanDefaults.ReaderPolicy);
            app.MapGet("/current", () => Results.Ok()).RequireAuthorization(FirebaseHumanDefaults.CurrentPolicy);
            app.MapGet("/writer", () => Results.Ok()).RequireAuthorization(FirebaseHumanDefaults.WriterCurrentPolicy);
            app.MapGet("/admin", () => Results.Ok()).RequireAuthorization(FirebaseHumanDefaults.AdminCurrentPolicy);
            app.MapPost("/admin-change", (HttpContext http, UserDbContext db, IUserManagementUnitOfWork uow) =>
                CommitFixtureAsync(http, db, uow, userId)).RequireAuthorization(FirebaseHumanDefaults.AdminCurrentPolicy);
            try
            {
                await using var scope = app.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<UserDbContext>();
                db.Users.Add(new User { UserId = userId, Email = "fixture@example.test", UserName = "Fixture", Role = role });
                db.UserIdentities.Add(new UserIdentity { UserId = userId, Issuer = Issuer, ExternalUserId = SdkFixture.Uid });
                db.ClaimsSyncStates.Add(new ClaimsSyncState
                {
                    UserId = userId, DesiredVersion = 2, SyncedVersion = 2,
                    Status = ClaimsSyncStatuses.Synced, PendingActions = ClaimsSyncActions.None
                });
                await db.SaveChangesAsync(Ct);
                await app.StartAsync(Ct);
                return new TestHost(app, app.GetTestClient(), firebase, userId);
            }
            catch
            {
                await app.DisposeAsync();
                firebase.Dispose();
                throw;
            }
        }

        internal HttpClient Http => client;
        internal async Task ChangeFriendsAsync(Func<UserDbContext, Task> change)
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<UserDbContext>();
            await change(db);
            await db.SaveChangesAsync(Ct);
        }

        internal HttpMessageHandler CreateHandler() => app.GetTestServer().CreateHandler();

        internal string Token(string role) => Firebase.Token(appUserId: UserId, role: role, version: 2);

        internal async Task ExpectAsync(string path, string? token, HttpStatusCode status, HttpMethod? method = null)
        {
            using var request = new HttpRequestMessage(method ?? HttpMethod.Get, path);
            if (token is not null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await client.SendAsync(request, Ct);
            Assert.Equal(status, response.StatusCode);
            if (status == HttpStatusCode.ServiceUnavailable)
            {
                Assert.Equal(TimeSpan.FromSeconds(60), response.Headers.RetryAfter?.Delta);
                Assert.Contains("authorization_unavailable", await response.Content.ReadAsStringAsync(Ct));
            }
            if (status == HttpStatusCode.Unauthorized)
                Assert.Contains(response.Headers.WwwAuthenticate, value => value.Scheme == "Bearer");
        }

        internal async Task ChangeAsync(Action<UserDbContext, User, UserIdentity, ClaimsSyncState> change)
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<UserDbContext>();
            change(db, await db.Users.SingleAsync(Ct), await db.UserIdentities.SingleAsync(Ct), await db.ClaimsSyncStates.SingleAsync(Ct));
            await db.SaveChangesAsync(Ct);
        }

        private static async Task<IResult> CommitFixtureAsync(HttpContext http, UserDbContext db, IUserManagementUnitOfWork uow, Guid userId)
        {
            var user = await db.Users.SingleAsync(http.RequestAborted);
            user.UserName = "Updated";
            var result = await uow.CommitAsFirebaseAdminAsync(http.User, http.Request.Headers.Authorization.ToString()["Bearer ".Length..],
                new UserAuditLog
                {
                    ActorUserId = userId, TargetUserId = userId, Action = "FixtureChange", Result = UserAuditResults.Success,
                    ActorIdKind = UserAuditIdKinds.InternalUserId, TargetIdKind = UserAuditIdKinds.InternalUserId,
                    OperationId = "fixture-operation"
                }, new byte[32], http.RequestAborted);
            return result.IsSuccessful ? Results.NoContent() : Results.StatusCode(
                Assert.IsType<CurrentUserAuthorizationException>(result.Error).Failure switch
                {
                    CurrentUserAuthorizationFailure.Forbidden => StatusCodes.Status403Forbidden,
                    CurrentUserAuthorizationFailure.Unauthenticated => StatusCodes.Status401Unauthorized,
                    _ => StatusCodes.Status503ServiceUnavailable
                });
        }

        /// <summary>試験ホストと SDK を解放する。</summary>
        public async ValueTask DisposeAsync()
        {
            client.Dispose();
            await app.DisposeAsync();
            Firebase.Dispose();
        }
    }

    private sealed class DatabaseFault : IQueryExpressionInterceptor
    {
        /// <summary>最新照合の時間切れを注入する。</summary>
        public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData) =>
            throw new TimeoutException();
    }

    private sealed class TransactionReadObserver : DbCommandInterceptor
    {
        internal Func<Task>? OnAdminRecheck { get; set; }
        internal int Rechecks { get; private set; }

        /// <summary>管理者の DB 再確認直後に別接続から競合更新を試す。</summary>
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.Transaction?.IsolationLevel == IsolationLevel.Serializable &&
                command.CommandText.Contains("ClaimsSyncStates", StringComparison.Ordinal))
            {
                Rechecks++;
                if (OnAdminRecheck is not null) await OnAdminRecheck();
            }
            return result;
        }
    }
}
