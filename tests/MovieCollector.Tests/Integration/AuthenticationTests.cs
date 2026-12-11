using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Integration;

/// <summary>
/// 認証・認可・ユーザー識別を実際の HTTP パイプラインで検証する。
/// </summary>
public sealed class AuthenticationTests : IClassFixture<MovieCollectorApiFactory>
{
    private readonly MovieCollectorApiFactory _factory;

    /// <summary>テスト専用 DB のスキーマを準備する。</summary>
    public AuthenticationTests(MovieCollectorApiFactory factory)
    {
        _factory = factory;
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<MovieDbContext>().Database.EnsureCreated();
    }

    /// <summary>未認証リクエストは 401 になる。</summary>
    [Fact]
    public async Task 未認証では参照できない()
    {
        using var client = _factory.CreateTestClient();
        using var response = await client.GetAsync("/api/v1/countries");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>不明な認証情報は受け入れない。</summary>
    [Fact]
    public async Task 不明な認証情報は拒否される()
    {
        using var client = _factory.CreateTestClient("Unknown");
        using var response = await client.GetAsync("/api/v1/countries");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>本番の Reader ポリシーは各アプリロールで参照を許可する。</summary>
    [Theory]
    [InlineData("User")]
    [InlineData("Writer")]
    [InlineData("Admin")]
    public async Task ロールを持つユーザーは参照できる(string user)
    {
        using var client = _factory.CreateTestClient(user);
        using var response = await client.GetAsync("/api/v1/countries");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>認証済みでもロールがなければ 403 になる。</summary>
    [Fact]
    public async Task ロールがない場合は参照できない()
    {
        using var client = _factory.CreateTestClient("NoRole");
        using var response = await client.GetAsync("/api/v1/countries");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>User は共有カタログを書き換えられない。</summary>
    [Fact]
    public async Task 一般ユーザーはカタログへ登録できない()
    {
        using var client = _factory.CreateTestClient("User");
        using var response = await client.PostAsJsonAsync("/api/v1/genres", "禁止されたジャンル");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>Writer と Admin は本番のサービスとリポジトリを通して登録できる。</summary>
    [Theory]
    [InlineData("Writer")]
    [InlineData("Admin")]
    public async Task 編集権限があればカタログへ登録できる(string user)
    {
        var name = $"結合テスト-{Guid.NewGuid()}";
        using var client = _factory.CreateTestClient(user);
        using var response = await client.PostAsJsonAsync("/api/v1/genres", name);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        Assert.True(await db.Genres.AnyAsync(genre => genre.Name == name));
    }

    /// <summary>同じ映画の個人データが oid ごとに分離される。</summary>
    [Fact]
    public async Task 別ユーザーのWishlistは参照できない()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        var movie = new Movie { Title = "Wishlist 結合テスト" };
        db.Movies.Add(movie);
        await db.SaveChangesAsync();
        var path = $"/api/v1/users/me/movies/{movie.Id}/wishlist";

        using var owner = _factory.CreateTestClient("User");
        using var other = _factory.CreateTestClient("OtherUser");
        using var saved = await owner.PutAsync(path, null);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        using var ownWishlist = await owner.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, ownWishlist.StatusCode);
        using var otherWishlist = await other.GetAsync(path);
        Assert.Equal(HttpStatusCode.NotFound, otherWishlist.StatusCode);
    }
}
