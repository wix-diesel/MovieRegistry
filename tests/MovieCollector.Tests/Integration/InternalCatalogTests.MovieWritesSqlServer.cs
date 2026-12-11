using System.Net;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Controllers;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Integration;

public sealed partial class InternalCatalogTests
{
    private const string MovieSqlServerVariable = "COLLECTOR_TEST_SQLSERVER";
    private const string PublicMovies = "/api/v1/movies";

    /// <summary>関連の外部キー違反を起こし、公開・内部の映画保存が部分更新を残さないことを確認する。</summary>
    [MovieWriteSqlServerTheory]
    [InlineData(false, "POST")]
    [InlineData(false, "PUT")]
    [InlineData(false, "PATCH")]
    [InlineData(true, "POST")]
    [InlineData(true, "PUT")]
    public async Task SqlServerMovieWriteRollsBackOnRelationFailure(bool catalog, string method)
    {
        await using var database = new MovieWriteDatabase();
        var cache = new Mock<IMovieCacheService>();
        var queue = new Mock<IMovieWatchProviderQueue>();
        using var host = CreateHost(services =>
        {
            database.Configure(services);
            ConfigureNotifications(services, cache.Object, queue.Object);
        });
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        var genre = new Genre { Name = "既存ジャンル" };
        var tag = new Tag { Name = "既存タグ", Kind = TagKind.Movie };
        var person = new Person { Name = "既存の出演者" };
        db.AddRange(genre, tag, person);
        await db.SaveChangesAsync(Ct);

        var seed = JsonNode.Parse(NewMovie)!;
        seed["genreIds"] = new JsonArray(genre.Id);
        seed["tagIds"] = new JsonArray(tag.Id);
        seed["credits"] = JsonSerializer.SerializeToNode(new { cast = new[] { new { personId = person.Id, characterName = "既存の役" } } });
        seed["images"] = JsonNode.Parse("""[{"path":"https://example.test/movie.png"}]""");
        var create = method == "POST";
        long id = 0;
        if (!create)
        {
            using var created = await Send(host.Client, "POST", Prefix + "movies", seed.ToJsonString(), Token());
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            id = JsonNode.Parse(await created.Content.ReadAsStringAsync(Ct))!["id"]!.GetValue<long>();
            cache.Invocations.Clear();
            queue.Invocations.Clear();
        }

        var failure = seed.DeepClone();
        failure["title"] = "ロールバック対象";
        failure["genreIds"] = create ? seed["genreIds"]!.DeepClone() : new JsonArray();
        switch (method)
        {
            case "POST": failure["productionCompanyIds"] = new JsonArray(int.MaxValue); break;
            case "PUT": failure["credits"] = JsonNode.Parse("""{"cast":[{"personId":2147483647,"characterName":"不正な役"}]}"""); break;
            case "PATCH": failure["seriesIds"] = new JsonArray(int.MaxValue); break;
        }

        if (catalog || method == "PATCH")
        {
            var path = catalog ? Prefix + "movies" : PublicMovies;
            using var response = await Send(host.Client, method, create ? path : $"{path}/{id}",
                failure.ToJsonString(), catalog ? Token() : "Writer");
            Assert.Equal(catalog ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.BadRequest, response.StatusCode);
        }
        else
        {
            // 公開 POST と PUT のエラーはコントローラが返す例外型とステータスを確認する。
            using var writeScope = host.Factory.Services.CreateScope();
            var controller = ActivatorUtilities.CreateInstance<MoviesController>(writeScope.ServiceProvider);
            var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            json.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
            var result = create
                ? await controller.CreateMovieAsync(failure.Deserialize<MovieCreateDto>(json)!)
                : await controller.UpdateMovieAsync(id, failure.Deserialize<MovieUpdateDto>(json)!);
            var error = Assert.IsType<DbUpdateException>(Assert.IsType<BadRequestObjectResult>(result.Result).Value);
            Assert.Equal(547, Assert.IsType<SqlException>(error.InnerException).Number);
        }

        Assert.Empty(cache.Invocations);
        Assert.Empty(queue.Invocations);
        if (create)
        {
            Assert.Empty(await db.Movies.ToListAsync(Ct));
            Assert.Empty(await db.MovieGenres.ToListAsync(Ct));
            Assert.Empty(await db.MovieTags.ToListAsync(Ct));
            Assert.Empty(await db.MovieCredits.ToListAsync(Ct));
            Assert.Empty(await db.Images.ToListAsync(Ct));
            Assert.Empty(await db.ExternalIds.ToListAsync(Ct));
        }
        else
        {
            Assert.Equal("test", (await db.Movies.SingleAsync(Ct)).Title);
            Assert.Equal(genre.Id, (await db.MovieGenres.SingleAsync(Ct)).GenreId);
            Assert.Equal(tag.Id, (await db.MovieTags.SingleAsync(Ct)).TagId);
            Assert.Equal(person.Id, (await db.MovieCredits.SingleAsync(Ct)).PersonId);
            Assert.Equal("https://example.test/movie.png", (await db.Images.SingleAsync(Ct)).Path);
            Assert.Equal("574", (await db.ExternalIds.SingleAsync(Ct)).ExternalId);
        }
    }

    /// <summary>別接続でコミット済みの値を確認し、通知障害時も成功応答と保存内容が維持されることを検証する。</summary>
    [MovieWriteSqlServerTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SqlServerMovieWriteNotifiesOnceAfterCommit(bool catalog)
    {
        await using var database = new MovieWriteDatabase();
        using var reader = database.CreateContext();
        var cache = new Mock<IMovieCacheService>();
        var queue = new Mock<IMovieWatchProviderQueue>();
        var invalidated = new List<(string Title, string[] Keys)>();
        var queued = new List<string>();
        cache.Setup(item => item.InvalidateAsync(It.IsAny<long>(), It.IsAny<IEnumerable<ExternalServiceId>>()))
            .Returns(async (long id, IEnumerable<ExternalServiceId> keys) =>
            {
                var title = await reader.Movies.Where(movie => movie.Id == id).Select(movie => movie.Title).SingleAsync(Ct);
                invalidated.Add((title, keys.Select(key => $"{key.Provider}/{key.ExternalId}").Order().ToArray()));
                throw new InvalidOperationException("キャッシュ通知の障害");
            });
        queue.Setup(item => item.TryEnqueue(It.IsAny<long>())).Returns((long id) =>
        {
            queued.Add(reader.Movies.Where(movie => movie.Id == id).Select(movie => movie.Title).Single());
            throw new InvalidOperationException("キュー通知の障害");
        });
        using var host = CreateHost(services =>
        {
            database.Configure(services);
            ConfigureNotifications(services, cache.Object, queue.Object);
        });
        var path = catalog ? Prefix + "movies" : PublicMovies;
        var token = catalog ? Token() : "Writer";
        using var created = await Send(host.Client, "POST", path, NewMovie, token);
        Assert.Equal(catalog ? HttpStatusCode.Created : HttpStatusCode.OK, created.StatusCode);
        var id = JsonNode.Parse(await created.Content.ReadAsStringAsync(Ct))!["id"]!.GetValue<long>();

        var update = JsonNode.Parse(NewMovie)!;
        update["title"] = "変更後";
        update["externalIds"]!.AsArray().Add(JsonNode.Parse("""{"provider":"Imdb","externalId":"tt1234567"}"""));
        update["externalIds"]![0]!["externalId"] = "575";
        using var updated = await Send(host.Client, "PUT", $"{path}/{id}", update.ToJsonString(), token);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        // 外部 ID に変更がなくても、同じキャッシュキーを重複して渡さない。
        update["title"] = "再更新";
        using var repeated = await Send(host.Client, "PUT", $"{path}/{id}", update.ToJsonString(), token);
        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        if (catalog)
        {
            using var conflict = await Send(host.Client, "POST", path, update.ToJsonString(), token);
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        }

        Assert.Collection(invalidated,
            entry => { Assert.Equal("test", entry.Title); Assert.Equal(["Tmdb/574"], entry.Keys); },
            entry => { Assert.Equal("変更後", entry.Title); Assert.Equal(["Imdb/tt1234567", "Tmdb/574", "Tmdb/575"], entry.Keys); },
            entry => { Assert.Equal("再更新", entry.Title); Assert.Equal(["Imdb/tt1234567", "Tmdb/575"], entry.Keys); });
        Assert.Equal(["test"], queued);
        cache.Verify(item => item.InvalidateAsync(id, It.IsAny<IEnumerable<ExternalServiceId>>()), Times.Exactly(3));
        queue.Verify(item => item.TryEnqueue(id), Times.Once);
        Assert.Equal("再更新", (await reader.Movies.SingleAsync(Ct)).Title);
        Assert.Equal(2, await reader.ExternalIds.CountAsync(Ct));
    }

    /// <summary>公開 PATCH の書込み認可とタグの未指定・空配列の契約を保つ。</summary>
    [Fact]
    public async Task PublicMoviePatchPreservesOmittedTagsAndClearsExplicitEmptyTags()
    {
        using var host = CreateHost();
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        var movie = new Movie { Title = "test", Tags = [new Tag { Name = "既存タグ", Kind = TagKind.Movie }] };
        db.Movies.Add(movie);
        await db.SaveChangesAsync(Ct);
        var path = $"{PublicMovies}/{movie.Id}";

        using var denied = await Send(host.Client, "PATCH", path, """{"title":"拒否","tagIds":[]}""", "User");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        using var omitted = await Send(host.Client, "PATCH", path, """{"title":"維持"}""", "Writer");
        Assert.Equal(HttpStatusCode.OK, omitted.StatusCode);
        Assert.Single(JsonNode.Parse(await omitted.Content.ReadAsStringAsync(Ct))!["tags"]!.AsArray());

        using var cleared = await Send(host.Client, "PATCH", path, """{"title":"解除","tagIds":[]}""", "Writer");
        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.Empty(JsonNode.Parse(await cleared.Content.ReadAsStringAsync(Ct))!["tags"]!.AsArray());
        Assert.Empty(await db.MovieTags.AsNoTracking().ToListAsync(Ct));
    }

    private static void ConfigureNotifications(IServiceCollection services, IMovieCacheService cache, IMovieWatchProviderQueue queue)
    {
        services.RemoveAll<IMovieCacheService>();
        services.AddSingleton(cache);
        services.RemoveAll<IMovieWatchProviderQueue>();
        services.AddSingleton(queue);
        services.PostConfigure<MovieWatchProviderOptions>(options => options.Enabled = true);
    }

    private sealed class MovieWriteDatabase : IAsyncDisposable
    {
        private readonly string _connectionString = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable(MovieSqlServerVariable))
        {
            InitialCatalog = $"CollectorWrites_{Guid.NewGuid():N}"
        }.ConnectionString;

        internal MovieDbContext CreateContext() =>
            new(new DbContextOptionsBuilder<MovieDbContext>().UseSqlServer(_connectionString, options => options.CommandTimeout(5)).Options);

        internal void Configure(IServiceCollection services)
        {
            services.RemoveAll<MovieDbContext>();
            services.RemoveAll<DbContextOptions<MovieDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<MovieDbContext>>();
            services.AddDbContext<MovieDbContext>(options => options.UseSqlServer(_connectionString));
        }

        /// <summary>テスト用に作成したデータベースを削除する。</summary>
        public async ValueTask DisposeAsync()
        {
            await using var db = CreateContext();
            await db.Database.EnsureDeletedAsync();
        }
    }

    private sealed class MovieWriteSqlServerTheoryAttribute : TheoryAttribute
    {
        /// <summary>専用の SQL Server 接続が指定されている場合だけ実行する。</summary>
        public MovieWriteSqlServerTheoryAttribute(
            [CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
            : base(sourceFilePath, sourceLineNumber)
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(MovieSqlServerVariable)))
                Skip = $"{MovieSqlServerVariable} が未指定のため SQL Server 検証は未実施。";
        }
    }
}
