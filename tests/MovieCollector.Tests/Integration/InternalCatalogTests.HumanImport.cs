using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Identity.Client;
using Moq;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.Authorization;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.Background;
using MovieRegistry.Import.API.Application.Services;
using MovieRegistry.Import.API.Infrastructures;
using MovieRegistry.Import.API.Infrastructures.Repository;
using MovieRegister.Services;
using static MovieCollector.Shared.Authorization.AuthorizationCheckContract;

namespace MovieCollector.Tests.Integration;

public sealed partial class InternalCatalogTests
{
    private System.Security.Cryptography.RSA FixtureKey => keys.First;
    private const string RegisterCaller = "6e6d6268-dcc4-4c65-bfe0-577ffd37981c";
    private const string UserManagerResource = "8ab39e07-fdd8-4157-8aae-d8dd9282a6a1";
    private const string RegisterResource = "7bddc424-8f34-4e91-a1b1-265d1ab6eef0";

    /// <summary>再起動後は実行権がないタスクを停止し、文書未対応や文書判定障害があっても受付済みタスクを継続する。</summary>
    [Theory]
    [InlineData("demotion")]
    [InlineData("suspension")]
    [InlineData("stale-version")]
    [InlineData("firebase-unavailable")]
    [InlineData("usermanager-unavailable")]
    [InlineData("allowed")]
    [InlineData(DocumentActionRequired)]
    [InlineData(DocumentsUnavailable)]
    public async Task RestoredHumanImportChecksCurrentAuthorization(string state)
    {
        using var fixture = new HumanImportFixture(this);
        Guid taskId;
        using (var beforeRestart = fixture.Register())
        using (var client = Open(beforeRestart))
        {
            await InitializeAsync(beforeRestart);
            taskId = await SubmitAsync(client);
        }

        fixture.State = state;
        using var afterRestart = fixture.Register();
        using var after = Open(afterRestart);
        if (state is DocumentActionRequired or DocumentsUnavailable)
        {
            using var detail = await Send(after, "GET", $"/api/v1/tasks/{taskId:D}", null,
                Token(firebase: true, firebaseRole: "Writer"));
            Assert.Equal(state == DocumentActionRequired ? HttpStatusCode.Forbidden : HttpStatusCode.ServiceUnavailable,
                detail.StatusCode);
            var problem = await detail.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>(Ct);
            Assert.Equal(state, problem.GetProperty("code").GetString());
            Assert.Equal(0, fixture.TaskChecks);
        }

        var task = await RunWorkerAsync(afterRestart, taskId);
        var allowed = state is "allowed" or DocumentActionRequired or DocumentsUnavailable;
        var expected = allowed ? ImportTaskStatus.Completed
            : state is "firebase-unavailable" or "usermanager-unavailable" ? ImportTaskStatus.InProgress : ImportTaskStatus.Error;
        Assert.Equal(expected, task.Status);
        Assert.Equal(allowed ? (1, 1) : (0, 0), await fixture.CatalogCountsAsync());
        Assert.Equal(allowed ? 5 : 1, fixture.TaskChecks);
        Assert.Equal(!allowed, await HasStoredImportPayloadAsync(afterRestart, taskId));
        Assert.False(Directory.Exists(fixture.PayloadRoot));
    }

    /// <summary>別のホストが Ready または期限切れの処理中タスクを再開し、登録済みの映画を重複登録しません。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RestoredImportSkipsExistingMovieAndReplacesExpiredLease(bool expired)
    {
        using var fixture = new HumanImportFixture(this);
        Guid taskId;
        Guid staleLease = Guid.NewGuid();
        using (var beforeRestart = fixture.Register())
        using (var client = Open(beforeRestart))
        {
            await InitializeAsync(beforeRestart);
            var first = await SubmitAsync(client);
            Assert.Equal(ImportTaskStatus.Completed, (await RunWorkerAsync(beforeRestart, first)).Status);

            taskId = await SubmitAsync(client);
            if (expired)
            {
                var repository = beforeRestart.Services.GetRequiredService<IImportTaskRepository>();
                Assert.True(await repository.TryStartAsync(taskId, staleLease, Ct));
                await using var db = await beforeRestart.Services.GetRequiredService<IDbContextFactory<ImportTaskDbContext>>()
                    .CreateDbContextAsync(Ct);
                await db.ImportTasks.Where(t => t.TaskId == taskId).ExecuteUpdateAsync(update =>
                    update.SetProperty(t => t.ProcessingLeaseExpiresAt, DateTime.UtcNow.AddMinutes(-1)), Ct);
            }
        }

        using var afterRestart = fixture.Register();
        using var after = Open(afterRestart);
        var path = $"/api/v1/tasks/{taskId:D}";
        using var owned = await Send(after, "GET", path, null, Token(firebase: true, firebaseRole: "Writer"));
        Assert.Equal(HttpStatusCode.OK, owned.StatusCode);
        Assert.True(await HasStoredImportPayloadAsync(afterRestart, taskId));

        var task = await RunWorkerAsync(afterRestart, taskId);

        Assert.Equal(ImportTaskStatus.Completed, task.Status);
        Assert.Equal(1, task.SkipCount);
        Assert.Equal(0, task.SuccessCount);
        Assert.Equal((1, 1), await fixture.CatalogCountsAsync());
        Assert.False(await HasStoredImportPayloadAsync(afterRestart, taskId));
        Assert.False(Directory.Exists(fixture.PayloadRoot));
    }

    /// <summary>書込みの worker 側照会直後に剥奪されても、Collector の再照会でマスタ・映画の登録を止める。</summary>
    [Fact]
    public async Task CollectorDeniesRevocationAfterWorkerCheck()
    {
        using var fixture = new HumanImportFixture(this);
        using var register = fixture.Register();
        using var client = Open(register);
        await InitializeAsync(register);
        var taskId = await SubmitAsync(client);
        fixture.BeforeCatalogWrite = () => fixture.State = "demotion";

        var task = await RunWorkerAsync(register, taskId);

        Assert.Equal(ImportTaskStatus.Error, task.Status);
        Assert.Equal((0, 0), await fixture.CatalogCountsAsync());
        Assert.Equal(3, fixture.TaskChecks);
        Assert.True(await HasStoredImportPayloadAsync(register, taskId));
    }

    /// <summary>カタログの読取り・書込み用トークンを取得できない場合は後続アイテムを処理せず、ペイロードを保持する。</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CatalogTokenFailureStopsHumanImport(int taskChecksBeforeFailure)
    {
        using var fixture = new HumanImportFixture(this) { FailCatalogTokenAfterTaskChecks = taskChecksBeforeFailure };
        using var register = fixture.Register();
        using var client = Open(register);
        await InitializeAsync(register);
        var taskId = await SubmitAsync(client, movieCount: 2);

        var task = await RunWorkerAsync(register, taskId);

        Assert.Equal(ImportTaskStatus.InProgress, task.Status);
        Assert.Null(task.ProcessingLeaseId);
        Assert.Equal((0, 0), await fixture.CatalogCountsAsync());
        Assert.True(fixture.TaskChecks >= taskChecksBeforeFailure);
        Assert.InRange(fixture.CatalogTokenFailures, 1, 3);
        Assert.True(await HasStoredImportPayloadAsync(register, taskId));
    }

    /// <summary>直接の M2M 呼出しでタスクとの紐付けを検証し、CLI 専用 caller に人間の文書判定を適用しない。</summary>
    [Theory]
    [InlineData(DocumentActionRequired)]
    [InlineData(DocumentsUnavailable)]
    public async Task DirectCatalogWritesCannotBypassHumanTaskBinding(string documentState)
    {
        using var fixture = new HumanImportFixture(this);
        using var register = fixture.Register();
        using var client = Open(register);
        await InitializeAsync(register);
        var taskId = await SubmitAsync(client);
        var repository = register.Services.GetRequiredService<IImportTaskRepository>();
        var lease = Guid.NewGuid();
        Assert.True(await repository.TryStartAsync(taskId, lease, Ct));
        var valid = new ImportTaskContext(taskId, lease).ToString();

        Assert.Equal(HttpStatusCode.Forbidden, await fixture.WriteAsync(RegisterCaller, null));
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.WriteAsync(RegisterCaller, new ImportTaskContext(taskId, Guid.NewGuid()).ToString()));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.WriteAsync(RegisterCaller, $"{valid}.{Guid.NewGuid():D}"));
        Assert.Equal(HttpStatusCode.BadRequest, await fixture.WriteAsync(Caller, valid));
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.WriteAsync(Guid.NewGuid().ToString("D"), valid));
        using var fakeCallback = new HttpRequestMessage(HttpMethod.Post, ImportTaskContext.Route + "/check");
        fakeCallback.Headers.Authorization = new("Bearer", Token(ApplicationPermissions.ImportTaskVerify, RegisterCaller, audience: RegisterResource));
        fakeCallback.Headers.Add(ImportTaskContext.HeaderName, valid);
        using var response = await client.SendAsync(fakeCallback, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var forgedActor = new HttpRequestMessage(HttpMethod.Post, ImportTaskContext.Route + "/check")
        {
            Content = JsonContent.Create(new { actorId = Guid.NewGuid() })
        };
        forgedActor.Headers.Authorization = new("Bearer", Token(ApplicationPermissions.ImportTaskVerify, Caller, audience: RegisterResource));
        forgedActor.Headers.Add(ImportTaskContext.HeaderName, valid);
        using var rejectedActor = await client.SendAsync(forgedActor, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, rejectedActor.StatusCode);
        Assert.Equal(0, fixture.TaskChecks);

        fixture.State = "suspension";
        Assert.Equal(HttpStatusCode.Forbidden, await fixture.WriteAsync(RegisterCaller, valid));
        fixture.State = "usermanager-unavailable";
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await fixture.WriteAsync(RegisterCaller, valid));
        Assert.Equal((0, 0), await fixture.CatalogCountsAsync());
        fixture.State = documentState;
        Assert.Equal(HttpStatusCode.Created, await fixture.WriteAsync(Caller, null));
        Assert.Equal((0, 1), await fixture.CatalogCountsAsync());
        Assert.Equal(2, fixture.TaskChecks);
    }

    /// <summary>放送予定の書込み直前に Collector が依頼者の最新権限を照合する。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BroadcastImportChecksAuthorizationBeforeCatalogWrite(bool revoked)
    {
        using var fixture = new HumanImportFixture(this);
        var movieId = await fixture.SeedBroadcastMovieAsync();
        using var register = fixture.Register();
        using var client = Open(register);
        await InitializeAsync(register);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/broadcast-imports")
        {
            Content = JsonContent.Create(new
            {
                items = new[] { new { movieId, band = "BS", channelName = "認可テスト局",
                    startsAt = "2030-12-02T21:00:00+09:00", endsAt = "2030-12-02T23:00:00+09:00" } }
            })
        };
        request.Headers.Authorization = new("Bearer", Token(firebase: true, firebaseRole: "Writer"));
        using var receipt = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Accepted, receipt.StatusCode);
        var taskId = (await receipt.Content.ReadFromJsonAsync<AcceptedImport>(Ct))!.TaskId;
        Assert.EndsWith($"/api/v1/tasks/{taskId:D}", receipt.Headers.Location?.OriginalString);

        if (revoked) fixture.BeforeCatalogWrite = () => fixture.State = "demotion";
        var task = await RunWorkerAsync(register, taskId);

        Assert.Equal(revoked ? ImportTaskStatus.Error : ImportTaskStatus.Completed, task.Status);
        Assert.Equal(revoked ? 0 : 1, await fixture.BroadcastCountAsync());
        Assert.Equal(revoked, await HasStoredImportPayloadAsync(register, taskId));
    }

    /// <summary>放送予定ジョブで新規映画の全項目を保存し、実行権を失った場合は書込みを停止する。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BroadcastJobRegistersCompleteTmdbMovie(bool revoked)
    {
        using var fixture = new HumanImportFixture(this);
        using var register = fixture.Register();
        using var client = Open(register);
        await InitializeAsync(register);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/broadcast-imports")
        {
            Content = JsonContent.Create(new
            {
                registerMissingMovies = true,
                items = new[] { new { tmdbId = 550, band = "BS", channelName = "テスト局",
                    startsAt = "2030-12-02T21:00:00+09:00", endsAt = "2030-12-02T23:00:00+09:00" } }
            })
        };
        request.Headers.Authorization = new("Bearer", Token(firebase: true, firebaseRole: "Writer"));
        using var receipt = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Accepted, receipt.StatusCode);
        var taskId = (await receipt.Content.ReadFromJsonAsync<AcceptedImport>(Ct))!.TaskId;
        if (revoked) fixture.BeforeCatalogWrite = () => fixture.State = "demotion";
        var task = await RunWorkerAsync(register, taskId);

        if (revoked)
        {
            Assert.Equal(ImportTaskStatus.Error, task.Status);
            Assert.Equal(0, await fixture.BroadcastCountAsync());
            Assert.Equal((0, 0), await fixture.CatalogCountsAsync());
            Assert.True(await HasStoredImportPayloadAsync(register, taskId));
            return;
        }

        Assert.Equal(ImportTaskStatus.Completed, task.Status);
        Assert.Equal(1, task.SuccessCount);
        Assert.Equal(1, task.BroadcastMovieCount);
        Assert.Equal(1, await fixture.BroadcastCountAsync());
        var movie = await fixture.GetRegisteredMovieAsync();
        Assert.Equal("English overview", movie.Overview);
        Assert.Equal("https://image.tmdb.org/t/p/original/poster.jpg", Assert.Single(movie.Images).Path);
        Assert.Equal("出演者", Assert.Single(movie.Credits).Person?.Name);
        Assert.Contains(movie.ExternalIds, id => id.Provider == ExternalProvider.Imdb && id.ExternalId == "tt0137523");
    }

    /// <summary>Catalog が二件目を登録した直後に実行権を失っても、再開後に二重登録や件数ずれを起こさない。</summary>
    [Fact]
    public async Task ResumeAfterCatalogCommitKeepsOriginalOutcome()
    {
        using var fixture = new HumanImportFixture(this);
        Guid taskId;
        using (var first = fixture.Register())
        using (var client = Open(first))
        {
            await InitializeAsync(first);
            taskId = await SubmitAsync(client, movieCount: 3);
            fixture.AfterCatalogWrite = async (request, response) =>
            {
                if (response.StatusCode != HttpStatusCode.Created || request.RequestUri?.AbsolutePath != Prefix + "movies" ||
                    !request.Headers.TryGetValues(ImportItemContext.HeaderName, out var indexes) || indexes.Single() != "1")
                    return;

                await using var db = await first.Services.GetRequiredService<IDbContextFactory<ImportTaskDbContext>>().CreateDbContextAsync(Ct);
                await db.ImportTasks.Where(task => task.TaskId == taskId).ExecuteUpdateAsync(
                    setters => setters.SetProperty(task => task.ProcessingLeaseExpiresAt, DateTime.UtcNow.AddSeconds(-1)), Ct);
            };
            var executor = first.Services.GetRequiredService<ImportJobExecutor>();
            await executor.ExecuteAsync(taskId, Ct);
            var repository = first.Services.GetRequiredService<IImportTaskRepository>();
            var interrupted = await repository.GetAsync(taskId, Ct);
            Assert.Equal(1, interrupted!.ProcessedCount);
            Assert.Equal((2, 1), await fixture.CatalogCountsAsync());
            Assert.True(await HasStoredImportPayloadAsync(first, taskId));
        }

        fixture.AfterCatalogWrite = null;
        using var restarted = fixture.Register();
        using var after = Open(restarted);
        var task = await RunWorkerAsync(restarted, taskId);
        Assert.Equal(ImportTaskStatus.Completed, task.Status);
        Assert.Equal(3, task.SuccessCount);
        Assert.Equal(0, task.SkipCount);
        Assert.Equal(3, task.ProcessedCount);
        Assert.Equal((3, 1), await fixture.CatalogCountsAsync());
        Assert.False(await HasStoredImportPayloadAsync(restarted, taskId));
    }

    private async Task<Guid> SubmitAsync(HttpClient client, int movieCount = 1)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/movies/import/json")
        {
            Content = JsonContent.Create(Enumerable.Range(596, movieCount).Select(id => new
            {
                title = $"認可テスト映画{id}",
                genres = new[] { "認可テストジャンル" },
                externalIds = new[] { new { provider = "Tmdb", externalId = $"{id}" } }
            }))
        };
        request.Headers.Authorization = new("Bearer", Token(firebase: true, firebaseRole: "Writer"));
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AcceptedImport>(Ct))!.TaskId;
    }

    private static HttpClient Open(RegisterImportFactory factory) =>
        factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static async Task InitializeAsync(RegisterImportFactory factory)
    {
        await using var db = await factory.Services.GetRequiredService<IDbContextFactory<ImportTaskDbContext>>().CreateDbContextAsync(Ct);
        await db.Database.EnsureCreatedAsync(Ct);
    }

    private static async Task<bool> HasStoredImportPayloadAsync(RegisterImportFactory factory, Guid taskId)
    {
        await using var db = await factory.Services.GetRequiredService<IDbContextFactory<ImportTaskDbContext>>().CreateDbContextAsync(Ct);
        return await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM [ImportPayloads] WHERE [TaskId] = {taskId}")
            .SingleAsync(Ct) == 1;
    }

    private static async Task<MovieRegistry.Import.API.Domain.Entities.ImportTask> RunWorkerAsync(RegisterImportFactory factory, Guid taskId)
    {
        using var worker = ActivatorUtilities.CreateInstance<MovieImportBackgroundService>(factory.Services);
        await worker.StartAsync(Ct);
        var repository = factory.Services.GetRequiredService<IImportTaskRepository>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            while (true)
            {
                var task = await repository.GetAsync(taskId, timeout.Token);
                if (task is { Status: ImportTaskStatus.Completed or ImportTaskStatus.Error } or
                    { Status: ImportTaskStatus.InProgress, ProcessingLeaseId: null, ResumeAfter: not null })
                    return task;
                await Task.Delay(25, timeout.Token);
            }
        }
        finally
        {
            await worker.StopAsync(Ct);
        }
    }

    private static void AddTarget(IDictionary<string, string?> settings, string target, string route, string caller, string audience)
    {
        var prefix = "M2MClients:" + target + ":";
        settings[prefix + "BaseUrl"] = $"https://localhost{route.TrimEnd('/')}/";
        settings[prefix + "TenantId"] = Tenant;
        settings[prefix + "ClientId"] = caller;
        settings[prefix + "ClientSecret"] = "fixture";
        settings[prefix + "Scope"] = $"api://{audience}/.default";
    }

    private static void UseServiceToken(IServiceCollection services, string target, string token, Action? beforeAcquire = null)
    {
        var provider = new Mock<IEntraIdTokenProvider>();
        provider.Setup(value => value.GetAccessTokenAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() =>
        {
            beforeAcquire?.Invoke();
            return token;
        });
        services.AddKeyedSingleton<IEntraIdTokenProvider>(target, provider.Object);
    }

    private sealed record AcceptedImport(Guid TaskId);

    private sealed class HumanImportFixture : IDisposable
    {
        private readonly InternalCatalogTests _tests;
        private readonly string _root = Directory.CreateTempSubdirectory("human-import-").FullName;
        private readonly CatalogHost _catalog;
        private RegisterImportFactory? _register;
        private int _taskChecks;
        private int _catalogTokenFailures;
        internal string PayloadRoot => Path.Combine(_root, "payloads");
        internal string State { get; set; } = "allowed";
        internal int TaskChecks => _taskChecks;
        internal int CatalogTokenFailures => _catalogTokenFailures;
        internal int? FailCatalogTokenAfterTaskChecks { get; init; }
        internal Action? BeforeCatalogWrite { get; set; }
        internal Func<HttpRequestMessage, HttpResponseMessage, Task>? AfterCatalogWrite { get; set; }


        internal HumanImportFixture(InternalCatalogTests tests)
        {
            _tests = tests;
            _catalog = tests.CreateHost(services =>
            {
                UseServiceToken(services, "ImportTaskAuthorization", tests.Token(
                    ApplicationPermissions.ImportTaskVerify, Caller, audience: RegisterResource));
                services.AddHttpClient("ImportTaskAuthorization")
                    .ConfigurePrimaryHttpMessageHandler(() => new CurrentRegisterTransport(() => _register!.Server.CreateHandler()));
            }, humanImport: true, enforceDocuments: true);
        }

        internal RegisterImportFactory Register()
        {
            var checkToken = _tests.Token(ApplicationPermissions.UserAuthorizationCheck, RegisterCaller, audience: UserManagerResource);
            return _register = new RegisterImportFactory(this, _tests.FixtureKey, services =>
            {
                UseServiceToken(services, "Catalog", _tests.Token(caller: RegisterCaller), () =>
                {
                    if (FailCatalogTokenAfterTaskChecks is { } threshold && TaskChecks >= threshold)
                    {
                        Interlocked.Increment(ref _catalogTokenFailures);
                        throw new MsalServiceException("invalid_client", "テスト用のトークン取得失敗です。");
                    }
                });
                services.AddHttpClient("Catalog").ConfigurePrimaryHttpMessageHandler(() =>
                    new FixtureTransport(_catalog.Factory.Server.CreateHandler(), request =>
                    {
                        if (request.Method != HttpMethod.Get) BeforeCatalogWrite?.Invoke();
                    }, (request, response) => AfterCatalogWrite?.Invoke(request, response) ?? Task.CompletedTask));
                UseServiceToken(services, "UserAuthorization", checkToken);
                services.AddHttpClient("UserAuthorization").ConfigurePrimaryHttpMessageHandler(() =>
                    new CheckTaskTransport(this, checkToken));
            });
        }

        internal async Task<long> SeedBroadcastMovieAsync()
        {
            using var scope = _catalog.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            var movie = new Movie { Title = "放送予定の認可テスト映画" };
            db.Movies.Add(movie);
            await db.SaveChangesAsync(Ct);
            return movie.Id;
        }

        internal async Task<int> BroadcastCountAsync()
        {
            using var scope = _catalog.Factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<MovieDbContext>().MovieBroadcastSchedules.CountAsync(Ct);
        }

        internal async Task<Movie> GetRegisteredMovieAsync()
        {
            using var scope = _catalog.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            return await db.Movies.Include(movie => movie.Images).Include(movie => movie.ExternalIds)
                .Include(movie => movie.Credits).ThenInclude(credit => credit.Person).AsSplitQuery().SingleAsync(Ct);
        }

        internal async Task<(int Movies, int Genres)> CatalogCountsAsync()
        {
            using var scope = _catalog.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            return (await db.Movies.CountAsync(Ct), await db.Genres.CountAsync(Ct));
        }

        internal async Task<HttpStatusCode> WriteAsync(string caller, string? taskContext)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Prefix + "genres") { Content = JsonContent.Create("認可テスト") };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _tests.Token(caller: caller));
            if (taskContext is not null) request.Headers.Add(ImportTaskContext.HeaderName, taskContext);
            using var response = await _catalog.Client.SendAsync(request, Ct);
            return response.StatusCode;
        }

        public void Dispose()
        {
            _catalog.Dispose();
            Directory.Delete(_root, true);
        }

        internal sealed class CheckTaskTransport(HumanImportFixture fixture, string token) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Assert.True(request.Headers.Authorization?.Parameter == token, "Register 専用の照会資格情報が必要です。");
                var isTask = request.RequestUri!.AbsolutePath == Route + "/check-task";
                var reason = Allowed;
                if (isTask)
                {
                    Interlocked.Increment(ref fixture._taskChecks);
                    var saved = await request.Content!.ReadFromJsonAsync<TaskAuthorizationCheckRequest>(cancellationToken);
                    Assert.NotNull(saved);
                    Assert.Equal(Guid.Parse(Resource), saved.ActorId);
                    Assert.Equal(1, saved.Version);
                    Assert.Equal(ImportExecute, saved.Action);
                    if (fixture.State == "usermanager-unavailable") throw new HttpRequestException();
                    if (fixture.State == "firebase-unavailable") return new(HttpStatusCode.ServiceUnavailable);
                    if (fixture.State is not ("allowed" or DocumentActionRequired or DocumentsUnavailable))
                        reason = Denied;
                }
                else
                {
                    Assert.Equal(Route + "/check", request.RequestUri.AbsolutePath);
                    var submit = await request.Content!.ReadFromJsonAsync<AuthorizationCheckRequest>(cancellationToken);
                    Assert.Equal(ImportSubmit, submit!.Action);
                    if (fixture.State == DocumentsUnavailable)
                        return new(HttpStatusCode.ServiceUnavailable)
                        {
                            Content = JsonContent.Create(new { code = DocumentsUnavailable }, mediaType: new("application/problem+json"))
                        };
                    if (fixture.State == DocumentActionRequired)
                        reason = DocumentActionRequired;
                }

                var allowed = reason == Allowed;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new AuthorizationCheckDecision(allowed, reason, allowed ? 1 : null, Guid.NewGuid()))
                };
            }
        }

        private sealed class CurrentRegisterTransport(Func<HttpMessageHandler> handler) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                using var client = new HttpMessageInvoker(handler());
                return await client.SendAsync(request, cancellationToken);
            }
        }

        private sealed class FixtureTransport(HttpMessageHandler inner, Action<HttpRequestMessage> onSend,
            Func<HttpRequestMessage, HttpResponseMessage, Task> onResponse) : DelegatingHandler(inner)
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                onSend(request);
                var response = await base.SendAsync(request, cancellationToken);
                try
                {
                    if (request.Method != HttpMethod.Get)
                        await onResponse(request, response);
                    return response;
                }
                catch
                {
                    response.Dispose();
                    throw;
                }
            }
        }

        internal string DatabasePath => Path.Combine(_root, "register.db");
    }

    private sealed class RegisterImportFactory(HumanImportFixture fixture, System.Security.Cryptography.RSA key,
        Action<IServiceCollection> configure) : WebApplicationFactory<MovieRegistry.Import.API.Program>
    {
        private static Dictionary<string, string?> Settings()
        {
            var settings = new Dictionary<string, string?>
            {
                ["Firebase:ProjectId"] = "catalog-tests",
                ["MovieRegisterApi:UseInternalCatalog"] = "true",
                ["ConnectionStrings:ImportTasks"] = "Server=unused;Database=fixture;Trusted_Connection=True",
                ["Migrations:RunOnStartup"] = "false",
                ["EntraM2M:Instance"] = "https://login.microsoftonline.com/", ["EntraM2M:TenantId"] = Tenant,
                ["EntraM2M:ResourceClientId"] = RegisterResource, ["EntraM2M:Audience"] = RegisterResource,
                ["EntraM2M:TokenVersion"] = "2.0", ["EntraM2M:ValidIssuer"] = Issuer, ["EntraM2M:RequiredIdtyp"] = "app",
                ["EntraM2M:PermissionClientAllowlist:" + ApplicationPermissions.ImportTaskVerify + ":0"] = Caller,
            };
            AddTarget(settings, "Catalog", Prefix, RegisterCaller, Resource);
            AddTarget(settings, "UserAuthorization", Route, RegisterCaller, UserManagerResource);
            return settings;
        }

        protected override IHost CreateHost(IHostBuilder builder)
        {
            builder.ConfigureHostConfiguration(configuration => configuration.AddInMemoryCollection(Settings()));
            return base.CreateHost(builder);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(Settings()));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IHostedService>();
                services.RemoveAll<ImportTaskDbContext>();
                services.RemoveAll<DbContextOptions<ImportTaskDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<ImportTaskDbContext>>();
                services.RemoveAll<IDbContextFactory<ImportTaskDbContext>>();
                services.AddDbContextFactory<ImportTaskDbContext>(options =>
                    options.UseSqlite($"Data Source={fixture.DatabasePath};Pooling=False"));
                services.Configure<PayloadStorageOptions>(options => options.BasePath = fixture.PayloadRoot);
                services.AddHttpClient("FirebaseSigningKeys")
                    .ConfigurePrimaryHttpMessageHandler(() => new FirebaseKeysTransport(key));
                services.Configure<JwtBearerOptions>(EntraM2MDefaults.AuthenticationScheme,
                    options => options.Backchannel = new HttpClient(new MetadataTransport(key)));
                services.AddHttpClient<MovieRegister.Tmdb.TmdbApiClient>(client => client.BaseAddress = new Uri("https://tmdb.example.test/3/"))
                    .ConfigurePrimaryHttpMessageHandler(() => new TmdbBroadcastTransport());
                configure(services);
            });
        }
    }

    private sealed class TmdbBroadcastTransport : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!;
            var payload = path.AbsolutePath switch
            {
                "/3/movie/550" when path.Query.Contains("language=en-US", StringComparison.Ordinal) => """{"overview":"English overview"}""",
                "/3/movie/550" => """
                    {"id":550,"title":"テスト映画","original_title":"Test Movie","overview":"",
                     "images":{"posters":[{"file_path":"/poster.jpg"}]},"credits":{"cast":[{"id":10,"character":"役名"}]},
                     "external_ids":{"imdb_id":"tt0137523"}}
                    """,
                "/3/person/10" => """{"id":10,"name":"出演者"}""",
                "/3/person/10/translations" => """{"translations":[]}""",
                _ => throw new InvalidOperationException($"想定外の TMDB 経路です。{path.AbsolutePath}")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(payload) });
        }
    }
}
