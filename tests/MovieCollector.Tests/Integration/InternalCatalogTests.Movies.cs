using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotNext;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.Options;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.FileStorage;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Controllers.InternalCatalog;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Integration;

/// <summary>内部映画・画像の HTTP 契約と個人データ・ストレージ境界を検証する。</summary>
public sealed partial class InternalCatalogTests
{
    private const string NewMovie = "{\"title\":\"test\",\"externalIds\":[{\"provider\":\"Tmdb\",\"externalId\":\"574\"}]}";

    /// <summary>映画の五操作。経路制約も runtime の照合に使う。</summary>
    public static IEnumerable<object?[]> MovieOperations =>
    [
        ["GET", "movies/search", null, 200], ["GET", "movies/{id:long}", null, 200],
        ["GET", "movies/external/{provider}/{externalId}", null, 200],
        ["POST", "movies", NewMovie, 201], ["PUT", "movies/{id:long}", "{\"title\":\"updated\"}", 200]
    ];

    /// <summary>映画の登録・参照・検索・更新が本番の認証から DB まで単独で動作する。</summary>
    [Fact]
    public async Task ApplicationCanCreateReadSearchAndUpdateMovie()
    {
        using var host = CreateHost();
        using var created = await Send(host.Client, "POST", Prefix + "movies", NewMovie, Token());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var movie = JsonNode.Parse(await created.Content.ReadAsStringAsync(Ct))!;
        var id = movie["id"]!.GetValue<long>();
        AssertNoPersonalFields(movie);
        foreach (var path in new[] { $"movies/{id}", "movies/external/Tmdb/574", "movies/search?query=test&take=100&sortBy=title&sortOrder=asc", "movies/search" })
        {
            using var read = await Send(host.Client, "GET", Prefix + path, null, Token());
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            var json = await read.Content.ReadAsStringAsync(Ct);
            Assert.Contains("test", json);
            AssertNoPersonalFields(JsonNode.Parse(json)!);
        }
        using var updated = await Send(host.Client, "PUT", Prefix + $"movies/{id}", "{\"title\":\"updated\",\"runtime\":90}", Token());
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        AssertNoPersonalFields(JsonNode.Parse(await updated.Content.ReadAsStringAsync(Ct))!);
        foreach (var path in new[] { $"movies/{id}", "movies/external/Tmdb/574" })
        {
            using var read = await Send(host.Client, "GET", Prefix + path, null, Token());
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            Assert.Equal("updated", JsonNode.Parse(await read.Content.ReadAsStringAsync(Ct))!["title"]!.GetValue<string>());
        }

        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        Assert.Equal("updated", (await db.Movies.SingleAsync(Ct)).Title);
        Assert.Equal(90, (await db.Movies.SingleAsync(Ct)).Runtime);
        Assert.Single(await db.ExternalIds.ToListAsync(Ct));
    }

    /// <summary>全七操作で人間 token・permission 不足・caller 不一致・匿名を拒否する。</summary>
    [Theory]
    [InlineData("firebase", 401)]
    [InlineData("legacy-admin", 403)]
    [InlineData("permission", 403)]
    [InlineData("caller", 403)]
    [InlineData("anonymous", 401)]
    public async Task UnauthorizedCallersCannotUseMoviesOrImages(string scenario, int status)
    {
        using var host = CreateHost();
        var token = scenario switch
        {
            "firebase" => Token(firebase: true), "legacy-admin" => Token(permission: "Admin"),
            "permission" => Token(permission: ApplicationPermissions.UserAuthorizationCheck), "caller" => Token(caller: Resource), _ => null
        };
        foreach (var row in MovieOperations)
        {
            var path = ((string)row[1]!).Replace("{id:long}", "1").Replace("{provider}", "Tmdb").Replace("{externalId}", "574");
            using var response = await Send(host.Client, (string)row[0]!, Prefix + path, (string?)row[2], token);
            Assert.Equal(status, (int)response.StatusCode);
        }
        foreach (var kind in new[] { "movies", "persons" })
        {
            using var response = await SendImage(host, kind + "/1/images", token);
            Assert.Equal(status, (int)response.StatusCode);
        }
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        Assert.Empty(await db.Movies.ToListAsync(Ct));
        Assert.Empty(await db.Images.ToListAsync(Ct));
    }

    /// <summary>所有・Wishlist・個人評価・未知 query と不正な検索条件を黙殺しない。</summary>
    [Theory]
    [InlineData("movies/search?userId=1")]
    [InlineData("movies/search?ownedOnly=false")]
    [InlineData("movies/search?wishlistOnly=true")]
    [InlineData("movies/search?sortBy=reviewScore")]
    [InlineData("movies/search?sortBy=wishlistedAt")]
    [InlineData("movies/search?take=0")]
    [InlineData("movies/search?take=101")]
    [InlineData("movies/search?take=1&take=2")]
    [InlineData("movies/search?skip=-1")]
    [InlineData("movies/1?ownedOnly=true")]
    [InlineData("movies/external/Tmdb/574?userId=1")]
    [InlineData("movies/external/1/574")]
    [InlineData("movies/external/Unknown/574")]
    public async Task MovieReadRejectsPersonalAndInvalidInputs(string path)
    {
        using var host = CreateHost();
        using var response = await Send(host.Client, "GET", Prefix + path, null, Token());
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    /// <summary>トップレベル・入れ子の個人フィールド、保存元偽装、null 配列などを保存前に拒否する。</summary>
    [Theory]
    [InlineData("{\"userId\":\"private\"}")]
    [InlineData("{\"isOwned\":true}")]
    [InlineData("{\"reviewScore\":10}")]
    [InlineData("{\"images\":[{\"path\":\"../canary.txt\",\"source\":\"LocalStorage\"}]}")]
    [InlineData("{\"externalIds\":[{\"provider\":\"Tmdb\",\"externalId\":\"1\",\"userId\":\"private\"}]}")]
    [InlineData("{\"credits\":{\"cast\":[{\"personId\":1,\"owned\":true}]}}")]
    [InlineData("{\"credits\":{\"crew\":[{\"personId\":1,\"job\":\"Director\",\"reviewScore\":1}]}}")]
    [InlineData("{\"credits\":{\"userId\":\"private\"}}")]
    [InlineData("{\"images\":[null]}")]
    [InlineData("{\"externalIds\":[null]}")]
    [InlineData("{\"credits\":null}")]
    [InlineData("{\"countries\":null}")]
    [InlineData("{\"runtime\":-1}")]
    [InlineData("{\"id\":999}")]
    public async Task MovieWritesRejectInvalidContractsBeforeMutation(string patch)
    {
        using var host = CreateSeededMovieHost();
        foreach (var method in new[] { "POST", "PUT" })
        {
            var body = JsonNode.Parse(NewMovie)!.AsObject();
            foreach (var pair in JsonNode.Parse(patch)!.AsObject()) body[pair.Key] = pair.Value?.DeepClone();
            using var response = await Send(host.Client, method, Prefix + (method == "POST" ? "movies" : "movies/1"), body.ToJsonString(), Token());
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        Assert.Equal("seed", (await db.Movies.SingleAsync(Ct)).Title);
    }

    /// <summary>外部 ID の再送・別映画への付け替え・入力内重複を拒否し、更新前の状態を保持する。</summary>
    [Fact]
    public async Task DuplicateExternalIdsCannotCreateOrOverwriteCatalog()
    {
        using var host = CreateSeededMovieHost();
        using var first = await Send(host.Client, "POST", Prefix + "movies", NewMovie, Token());
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        using var duplicate = await Send(host.Client, "POST", Prefix + "movies", NewMovie, Token());
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var update = await Send(host.Client, "PUT", Prefix + "movies/1", NewMovie, Token());
        Assert.Equal(HttpStatusCode.Conflict, update.StatusCode);
        using var inputDuplicate = await Send(host.Client, "POST", Prefix + "movies", "{\"title\":\"bad\",\"externalIds\":[{\"provider\":\"Tmdb\",\"externalId\":\"10\"},{\"provider\":\"Tmdb\",\"externalId\":\"10\"}]}", Token());
        Assert.Equal(HttpStatusCode.BadRequest, inputDuplicate.StatusCode);
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        Assert.Equal(2, await db.Movies.CountAsync(Ct));
        Assert.Single(await db.ExternalIds.ToListAsync(Ct));
        Assert.Equal("seed", (await db.Movies.SingleAsync(movie => movie.Id == 1, Ct)).Title);
    }

    /// <summary>同じ映画の外部 ID は更新でき、人物の同一外部 ID は映画と衝突しない。</summary>
    [Fact]
    public async Task ExternalIdConflictIsScopedToOtherMovies()
    {
        using var host = CreateSeededMovieHost();
        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            db.ExternalIds.Add(new ExternalServiceId { PersonId = 1, Provider = ExternalProvider.Tmdb, ExternalId = "574" });
            await db.SaveChangesAsync(Ct);
        }
        using var created = await Send(host.Client, "POST", Prefix + "movies", NewMovie, Token());
        var id = JsonNode.Parse(await created.Content.ReadAsStringAsync(Ct))!["id"]!.GetValue<long>();
        using var updated = await Send(host.Client, "PUT", Prefix + $"movies/{id}", NewMovie, Token());
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
    }

    /// <summary>許可済み共有映画の更新でも個人の所有・Wishlist・レビューを変更しない。</summary>
    [Fact]
    public async Task MovieUpdatePreservesAllPersonalData()
    {
        using var host = CreateSeededMovieHost();
        var owner = Guid.NewGuid();
        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            db.UserMovieOwnerships.Add(new UserMovieOwnership { UserId = owner, MovieId = 1 });
            db.UserMovieWishlists.Add(new UserMovieWishlist { UserId = owner, MovieId = 1 });
            db.UserMovieReviews.Add(new UserMovieReview { UserId = owner, MovieId = 1, Rating = 8 });
            await db.SaveChangesAsync(Ct);
        }
        using var response = await Send(host.Client, "PUT", Prefix + "movies/1", "{\"title\":\"updated\"}", Token());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        AssertNoPersonalFields(JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!);
        using var verify = host.Factory.Services.CreateScope();
        var saved = verify.ServiceProvider.GetRequiredService<MovieDbContext>();
        Assert.Equal(owner, (await saved.UserMovieOwnerships.SingleAsync(Ct)).UserId);
        Assert.Equal(owner, (await saved.UserMovieWishlists.SingleAsync(Ct)).UserId);
        Assert.Equal(8, (await saved.UserMovieReviews.SingleAsync(Ct)).Rating);
    }

    /// <summary>画像を非同期変換へ渡し、公開ストレージへの原本の保存や内部 API からの削除を防ぐ。</summary>
    [Theory]
    [InlineData("movies")]
    [InlineData("persons")]
    public async Task ImageUploadPreservesStorageAndDeletionBoundary(string kind)
    {
        var storage = new Mock<IFileStorageService>(MockBehavior.Strict);
        var dispatcher = new Mock<IImageUploadDispatcher>(MockBehavior.Strict);
        const string outputUrl = "https://images.example.test/generated.webp";
        dispatcher.Setup(item => item.StageAsync(It.IsAny<Stream>(), "image/png", kind, 1,
            It.Is<Image>(image => image.Id > 0), It.IsAny<CancellationToken>())).ReturnsAsync(outputUrl);
        using var host = CreateSeededMovieHost(services =>
        {
            services.RemoveAll<IFileStorageService>();
            services.AddSingleton(storage.Object);
            services.RemoveAll<IImageUploadDispatcher>();
            services.AddSingleton(dispatcher.Object);
        });
        using var response = await SendImage(host, kind + "/1/images", Token(), fileName: "../../canary.png");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var image = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal("LocalStorage", image["source"]!.GetValue<string>());
        Assert.Equal("Pending", image["processingStatus"]!.GetValue<string>());
        Assert.Equal(outputUrl, image["path"]!.GetValue<string>());
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        var saved = await db.Images.SingleAsync(Ct);
        Assert.Equal(ImageSource.LocalStorage, saved.Source);
        Assert.Equal(kind == "movies" ? 1L : (long?)null, saved.MovieId);
        Assert.Equal(kind == "persons" ? 1L : (long?)null, saved.PersonId);
        foreach (var path in new[] { $"{kind}/1/images/{saved.Id}", $"{kind}/1" })
        {
            using var deleted = await Send(host.Client, "DELETE", Prefix + path, null, Token());
            Assert.False(deleted.IsSuccessStatusCode);
        }
        Assert.True(await db.Images.AnyAsync(item => item.Id == saved.Id, Ct));
        dispatcher.Verify(item => item.StageAsync(It.IsAny<Stream>(), "image/png", kind, 1,
            It.Is<Image>(image => image.Id == saved.Id), It.IsAny<CancellationToken>()), Times.Once);
        storage.VerifyNoOtherCalls();
    }

    /// <summary>サイズ・形式・追加 form・不存在リソースを拒否し、DB とストレージに残さない。</summary>
    [Theory]
    [InlineData("movies")]
    [InlineData("persons")]
    public async Task ImageUploadRejectsInvalidInputAndRollsBackStorageFailure(string kind)
    {
        var dispatcher = new Mock<IImageUploadDispatcher>(MockBehavior.Strict);
        dispatcher.Setup(item => item.StageAsync(It.IsAny<Stream>(), "image/png", kind, 1,
            It.IsAny<Image>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("テスト用の原本保存失敗"));
        using var host = CreateSeededMovieHost(services =>
        {
            services.RemoveAll<IImageUploadDispatcher>();
            services.AddSingleton(dispatcher.Object);
        });
        foreach (var scenario in new[] { "empty", "large", "format", "personal", "extra-file" })
        {
            using var response = await SendImage(host, kind + "/1/images", Token(), scenario);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }
        using var missing = await SendImage(host, kind + "/999/images", Token());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        dispatcher.VerifyNoOtherCalls();
        using var failure = await SendImage(host, kind + "/1/images", Token());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.StatusCode);
        using var scope = host.Factory.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<MovieDbContext>().Images.ToListAsync(Ct));
    }

    /// <summary>未検証の Human task context をサービス操作として受け入れない。</summary>
    [Fact]
    public async Task UnvalidatedHumanTaskContextIsRejectedAtResourceBoundary()
    {
        using var host = CreateHost();
        host.Client.DefaultRequestHeaders.Add(MovieCollector.Shared.Authorization.ImportTaskContext.HeaderName, "unvalidated");
        using var response = await Send(host.Client, "POST", Prefix + "movies", NewMovie, Token());
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var scope = host.Factory.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<MovieDbContext>().Movies.ToListAsync(Ct));
    }

    /// <summary>詳細・検索で個人装飾が付いていても専用応答に転送しない。</summary>
    [Fact]
    public async Task MovieProjectionAndSearchNeverUseServiceSubjectAsUser()
    {
        var service = new Mock<IMovieService>(MockBehavior.Strict);
        var movie = new MovieDetailDto { Id = 1, Title = "test", IsOwned = true,
            Series = [new SeriesDto { Id = 1, Name = "series", Movies = [new MovieSummaryDto { Title = "private", Owned = true }] }] };
        service.Setup(item => item.GetMovieByIdAsync(1)).ReturnsAsync(Result.FromValue(movie));
        var list = new MoviesList { Results = [new MovieSummaryDto { Id = 1, Title = "test", Owned = true, ReviewScore = 10 }] };
        service.Setup(item => item.GetMoviesAsync(0, 50, null, null, null, null, null, false, false, null)).ReturnsAsync(Result.FromValue(list));
        service.Setup(item => item.SearchMoviesByTitleAsync("test", 0, 50, null, null, null, false, false, null)).ReturnsAsync(Result.FromValue(list));
        using var host = CreateHost(services => { services.RemoveAll<IMovieService>(); services.AddSingleton(service.Object); });
        foreach (var path in new[] { "movies/1", "movies/search", "movies/search?query=test" })
        {
            using var response = await Send(host.Client, "GET", Prefix + path, null, Token());
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var json = await response.Content.ReadAsStringAsync(Ct);
            Assert.DoesNotContain("private", json);
            AssertNoPersonalFields(JsonNode.Parse(json)!);
        }
        service.VerifyAll();
    }

    /// <summary>関連保存が途中で失敗しても登録・更新を全て戻し、詳細を応答に含めない。</summary>
    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task MovieWriteRollsBackPartialDatabaseFailure(string method)
    {
        using var host = CreateSeededMovieHost();
        var body = JsonNode.Parse(NewMovie)!;
        body["genreIds"] = new JsonArray(99999);
        using var response = await Send(host.Client, method, Prefix + (method == "POST" ? "movies" : "movies/1"), body.ToJsonString(), Token());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("FOREIGN KEY", await response.Content.ReadAsStringAsync(Ct));
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        Assert.Equal("seed", (await db.Movies.SingleAsync(Ct)).Title);
        Assert.Empty(await db.ExternalIds.ToListAsync(Ct));
        Assert.Empty(await db.MovieGenres.ToListAsync(Ct));
    }

    /// <summary>登録・更新の commit 後にだけ配信取得を依頼する。</summary>
    [Fact]
    public async Task MovieRegistrationQueuesOnlyAfterTransactionCommit()
    {
        var queue = new Mock<IMovieWatchProviderQueue>(MockBehavior.Strict);
        CatalogHost? host = null;
        var observedCommittedMovie = false;
        queue.Setup(item => item.TryEnqueue(It.IsAny<long>())).Returns((long id) =>
        {
            using var scope = host!.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            Assert.Null(db.Database.CurrentTransaction);
            observedCommittedMovie = db.Movies.Single(movie => movie.Id == id).Title == "test";
            return true;
        });
        using (host = CreateHost(services =>
        {
            services.RemoveAll<IMovieWatchProviderQueue>(); services.AddSingleton(queue.Object);
            services.PostConfigure<MovieWatchProviderOptions>(options => options.Enabled = true);
        }))
        {
            using var response = await Send(host.Client, "POST", Prefix + "movies", NewMovie, Token());
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            queue.Verify(item => item.TryEnqueue(It.IsAny<long>()), Times.Once);
            Assert.True(observedCommittedMovie);
        }
    }

    /// <summary>PUT の参照置換でも既存の管理画像だけが保存元を維持し、偽造参照ではファイルを削除しない。</summary>
    [Fact]
    public async Task MovieImageReferencesCannotEscalateStorageOwnership()
    {
        using var host = CreateSeededMovieHost();
        const string genuine = "https://localhost/images/movies/1/genuine.png";
        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            db.Images.Add(new Image { MovieId = 1, Path = genuine, Source = ImageSource.LocalStorage });
            await db.SaveChangesAsync(Ct);
        }
        var body = JsonSerializer.Serialize(new { title = "updated", images = new[] { new { path = genuine }, new { path = "../canary.txt" } } });
        using var response = await Send(host.Client, "PUT", Prefix + "movies/1", body, Token());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var verify = host.Factory.Services.CreateScope();
        var images = await verify.ServiceProvider.GetRequiredService<MovieDbContext>().Images.ToListAsync(Ct);
        Assert.Equal(ImageSource.LocalStorage, images.Single(image => image.Path == genuine).Source);
        Assert.Equal(ImageSource.External, images.Single(image => image.Path == "../canary.txt").Source);
    }

    /// <summary>映画用でないタグを共有映画へ登録しない。</summary>
    [Theory]
    [InlineData(TagKind.User)]
    [InlineData(TagKind.Person)]
    public async Task MovieWritesRejectNonMovieTags(TagKind kind)
    {
        using var host = CreateHost();
        long tagId;
        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            var tag = new Tag { Name = "private", Kind = kind };
            db.Tags.Add(tag); await db.SaveChangesAsync(Ct); tagId = tag.Id;
        }
        var body = JsonNode.Parse(NewMovie)!;
        body["tagIds"] = new JsonArray(tagId);
        using var response = await Send(host.Client, "POST", Prefix + "movies", body.ToJsonString(), Token());
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var verify = host.Factory.Services.CreateScope();
        Assert.Empty(await verify.ServiceProvider.GetRequiredService<MovieDbContext>().Movies.ToListAsync(Ct));
    }

    /// <summary>検索以外の不存在とサービス障害も安全な応答になる。</summary>
    [Fact]
    public async Task MovieReadsDistinguishMissingResourcesAndServiceFailure()
    {
        using (var host = CreateHost())
        {
            foreach (var path in new[] { "movies/999", "movies/external/Tmdb/unknown" })
            {
                using var response = await Send(host.Client, "GET", Prefix + path, null, Token());
                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            }
            using var missing = await Send(host.Client, "PUT", Prefix + "movies/999", "{\"title\":\"test\"}", Token());
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            using var noKey = await Send(host.Client, "POST", Prefix + "movies", "{\"title\":\"test\"}", Token());
            Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        }
        var service = new Mock<IMovieService>();
        service.Setup(item => item.GetMovieByIdAsync(1)).ReturnsAsync(Result.FromException<MovieDetailDto>(new Exception("secret-connection")));
        using var failureHost = CreateHost(services => { services.RemoveAll<IMovieService>(); services.AddSingleton(service.Object); });
        using var failure = await Send(failureHost.Client, "GET", Prefix + "movies/1", null, Token());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failure.StatusCode);
        Assert.DoesNotContain("secret-connection", await failure.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>POST・PUT の client・操作・resource・結果だけを監査し、本文・token を記録しない。</summary>
    [Fact]
    public async Task MovieWriteAuditRecordsOperationAndResultWithoutRequestData()
    {
        var audit = new CatalogAuditCapture();
        using var host = CreateSeededMovieHost(services => services.AddSingleton<ILogger<CatalogWriteAuditFilter>>(audit));
        var token = Token();
        foreach (var (method, path, body, status) in new[]
        {
            ("POST", "movies", NewMovie, 201), ("POST", "movies", NewMovie, 409),
            ("PUT", "movies/1", "{\"title\":\"sensitive-content\"}", 200),
            ("PUT", "movies/1", "{\"title\":\"sensitive-content\",\"owned\":true}", 400)
        })
        {
            using var response = await Send(host.Client, method, Prefix + path, body, token);
            Assert.Equal(status, (int)response.StatusCode);
        }
        var entries = audit.Entries.ToArray();
        Assert.Equal(new[] { 201, 409, 200, 400 }, entries.Select(entry => (int)entry["Status"]!).ToArray());
        Assert.All(entries, entry =>
        {
            Assert.Equal(Caller, entry["Client"]);
            Assert.Equal("service-subject", entry["Subject"]);
            Assert.Equal("Service", entry["Actor"]);
            Assert.DoesNotContain(token, string.Join(" ", entry.Values));
            Assert.DoesNotContain("sensitive-content", string.Join(" ", entry.Values));
        });
        Assert.Equal("PUT", entries[2]["Operation"]);
        Assert.Equal("internal/v1/catalog/movies/{id:long}", entries[2]["Resource"]);
        Assert.Equal("1", entries[2]["ResourceId"]?.ToString());
    }

    private sealed class CatalogAuditCapture : ILogger<CatalogWriteAuditFilter>
    {
        internal ConcurrentQueue<Dictionary<string, object?>> Entries { get; } = new();
        /// <summary>スコープを持たない。</summary>
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        /// <summary>監査ログを捕捉する。</summary>
        public bool IsEnabled(LogLevel logLevel) => true;
        /// <summary>構造化項目を捕捉する。</summary>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue(((IEnumerable<KeyValuePair<string, object?>>)state!).ToDictionary(item => item.Key, item => item.Value));
    }

    /// <summary>独立した DB 接続で同じ外部 ID を同時送信しても、映画を二重登録しない。</summary>
    [Fact]
    public async Task ConcurrentMovieRegistrationDoesNotDuplicateExternalId()
    {
        var path = Path.Combine(Path.GetTempPath(), "catalog-concurrency-" + Guid.NewGuid() + ".db");
        try
        {
            using var host = CreateHost(services =>
            {
                services.RemoveAll<MovieDbContext>();
                services.RemoveAll<DbContextOptions<MovieDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<MovieDbContext>>();
                services.AddDbContext<MovieDbContext>(options => options.UseSqlite($"Data Source={path};Default Timeout=1;Pooling=False"));
            });
            var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
                Task.Run(() => Send(host.Client, "POST", Prefix + "movies", NewMovie, Token()), Ct)));
            try
            {
                Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
                Assert.All(responses, response => Assert.True(response.StatusCode is HttpStatusCode.Created or HttpStatusCode.Conflict or HttpStatusCode.ServiceUnavailable));
            }
            finally { foreach (var response in responses) response.Dispose(); }
            using var retry = await Send(host.Client, "POST", Prefix + "movies", NewMovie, Token());
            Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
            using var scope = host.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            Assert.Single(await db.Movies.ToListAsync(Ct));
            Assert.Single(await db.ExternalIds.ToListAsync(Ct));
        }
        finally { File.Delete(path); }
    }

    /// <summary>既存の配役・マスタ・外部 ID・画像参照の登録と置換・空配列保持仕様を維持する。</summary>
    [Fact]
    public async Task MovieWritePreservesExistingRelationReplacementSemantics()
    {
        using var host = CreateSeededMovieHost();
        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            db.Genres.Add(new Genre { Id = 1, Name = "genre" });
            db.Series.Add(new Series { Id = 1, Name = "series" });
            db.Tags.Add(new Tag { Id = 1, Name = "tag", Kind = TagKind.Movie });
            db.ProductionCompanies.Add(new ProductionCompany { Id = 1, Name = "company" });
            await db.SaveChangesAsync(Ct);
        }
        var body = JsonNode.Parse(NewMovie)!;
        body["countries"] = new JsonArray("JP"); body["languages"] = new JsonArray("ja");
        body["releasedDate"] = "2000-01-01"; body["runtime"] = 90;
        foreach (var field in new[] { "genreIds", "seriesIds", "tagIds", "productionCompanyIds" }) body[field] = new JsonArray(1);
        body["credits"] = JsonNode.Parse("{\"cast\":[{\"personId\":1,\"characterName\":\"cast\"}],\"crew\":[{\"personId\":1,\"job\":\"Director\"}]}");
        body["images"] = JsonNode.Parse("[{\"path\":\"https://example.test/image.png\"}]");
        using var created = await Send(host.Client, "POST", Prefix + "movies", body.ToJsonString(), Token());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var movie = JsonNode.Parse(await created.Content.ReadAsStringAsync(Ct))!;
        AssertNoPersonalFields(movie);
        var id = movie["id"]!.GetValue<long>();
        foreach (var field in new[] { "genres", "series", "tags", "productionCompanies", "images", "externalIds" }) Assert.Single(movie[field]!.AsArray());
        Assert.Single(movie["credits"]!["cast"]!.AsArray()); Assert.Single(movie["credits"]!["crew"]!.AsArray());
        using var updated = await Send(host.Client, "PUT", Prefix + $"movies/{id}", "{\"title\":\"updated\"}", Token());
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var saved = JsonNode.Parse(await updated.Content.ReadAsStringAsync(Ct))!;
        Assert.Equal(90, saved["runtime"]!.GetValue<int>());
        Assert.Equal("2000-01-01", saved["releasedDate"]!.GetValue<string>());
        foreach (var field in new[] { "genres", "series", "tags", "productionCompanies" }) Assert.Empty(saved[field]!.AsArray());
        foreach (var field in new[] { "images", "externalIds" }) Assert.Single(saved[field]!.AsArray());
        Assert.Single(saved["credits"]!["cast"]!.AsArray());
    }

    /// <summary>ファイルサイズ上限ちょうどの 10 MiB は映画・人物とも許可する。</summary>
    [Theory]
    [InlineData("movies")]
    [InlineData("persons")]
    public async Task ImageUploadAcceptsTenMiBBoundary(string kind)
    {
        var dispatcher = new Mock<IImageUploadDispatcher>();
        long uploadedLength = 0;
        dispatcher.Setup(item => item.StageAsync(It.IsAny<Stream>(), "image/png", kind, 1,
                It.IsAny<Image>(), It.IsAny<CancellationToken>()))
            .Callback<Stream, string, string, long, Image, CancellationToken>((stream, _, _, _, _, _) => uploadedLength = stream.Length)
            .ReturnsAsync("https://images.example.test/generated.webp");
        using var host = CreateSeededMovieHost(services =>
        {
            services.RemoveAll<IImageUploadDispatcher>();
            services.AddSingleton(dispatcher.Object);
        });
        using var response = await SendImage(host, kind + "/1/images", Token(), "max");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(10 * 1024 * 1024, uploadedLength);
    }

    private CatalogHost CreateSeededMovieHost(Action<IServiceCollection>? configure = null)
    {
        var host = CreateHost(configure);
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        db.Movies.Add(new Movie { Id = 1, Title = "seed" });
        db.Persons.Add(new Person { Id = 1, Name = "seed" });
        db.SaveChanges();
        return host;
    }

    private async Task<HttpResponseMessage> SendImage(CatalogHost host, string path, string? token, string scenario = "valid", string fileName = "test.png")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Prefix + path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(scenario == "empty" ? [] : new byte[scenario == "large" ? 10 * 1024 * 1024 + 1 : scenario == "max" ? 10 * 1024 * 1024 : 12]);
        content.Headers.ContentType = new MediaTypeHeaderValue(scenario == "format" ? "text/html" : "image/png");
        form.Add(content, "file", fileName);
        if (scenario == "personal") form.Add(new StringContent("private"), "userId");
        if (scenario == "extra-file") form.Add(new ByteArrayContent([1]), "file", "extra.png");
        request.Content = form;
        return await host.Client.SendAsync(request, Ct);
    }
}
