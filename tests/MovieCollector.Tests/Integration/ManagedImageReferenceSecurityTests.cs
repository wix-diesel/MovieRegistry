using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Integration;

/// <summary>クライアント由来の画像参照と管理ストレージを分離します。</summary>
public sealed class ManagedImageReferenceSecurityTests : IDisposable
{
    private readonly MovieCollectorApiFactory _factory = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "image-reference-security-" + Guid.NewGuid());

    /// <summary>隔離した保存先と DB を準備します。</summary>
    public ManagedImageReferenceSecurityTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "images"));
        _factory.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath = _root;
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        db.Database.EnsureCreated();
        db.Movies.Add(new Movie { Id = 1, Title = "テスト用" });
        db.SaveChanges();
    }

    /// <summary>偽造したパスを映画に登録しても、そのファイルを削除しません。</summary>
    [Fact]
    public async Task ForgedMovieImageCannotDeleteLocalFile()
    {
        var canary = Path.Combine(_root, "canary.txt");
        await File.WriteAllTextAsync(canary, "original");
        using var client = _factory.CreateTestClient("Writer");
        using var updated = await client.PutAsJsonAsync("/api/v1/movies/1", new
        {
            title = "テスト用", images = new[] { new { path = "../canary.txt", source = "LocalStorage" } }
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        long imageId;
        using (var scope = _factory.Services.CreateScope())
        {
            var image = await scope.ServiceProvider.GetRequiredService<MovieDbContext>().Images.SingleAsync();
            Assert.Equal(ImageSource.External, image.Source);
            imageId = image.Id;
        }
        using var deleted = await client.DeleteAsync($"/api/v1/movies/1/images/{imageId}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal("original", await File.ReadAllTextAsync(canary));
    }

    /// <summary>既存の管理画像は映画更新後も正しく保持し、削除できます。</summary>
    [Fact]
    public async Task ExistingManagedMovieImageRemainsDeletable()
    {
        const string url = "https://localhost/images/movies/1/genuine.png";
        var folder = Path.Combine(_root, "images", "movies", "1");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "genuine.png");
        await File.WriteAllTextAsync(path, "image");
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            db.Images.Add(new Image { MovieId = 1, Path = url, Source = ImageSource.LocalStorage });
            await db.SaveChangesAsync();
        }
        using var client = _factory.CreateTestClient("Writer");
        using var updated = await client.PutAsJsonAsync("/api/v1/movies/1", new { title = "更新", images = new[] { new { path = url } } });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        long imageId;
        using (var scope = _factory.Services.CreateScope())
        {
            var image = await scope.ServiceProvider.GetRequiredService<MovieDbContext>().Images.SingleAsync();
            Assert.Equal(ImageSource.LocalStorage, image.Source);
            imageId = image.Id;
        }
        using var deleted = await client.DeleteAsync($"/api/v1/movies/1/images/{imageId}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.False(File.Exists(path));
    }

    /// <summary>人物の管理画像IDを使って保存先を差し替える操作を拒否します。</summary>
    [Fact]
    public async Task ManagedPersonImagePathCannotBeChanged()
    {
        long personId;
        long imageId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            var person = new Person { Name = "テスト用", Images = [new Image { Path = "https://localhost/images/persons/1/photo.png", Source = ImageSource.LocalStorage }] };
            db.Persons.Add(person);
            await db.SaveChangesAsync();
            personId = person.Id;
            imageId = person.Images.Single().Id;
        }
        using var client = _factory.CreateTestClient("Writer");
        using var updated = await client.PutAsJsonAsync($"/api/v1/persons/{personId}", new
        {
            name = "テスト用", imageUrls = new[] { new { id = imageId, path = "../canary.txt" } }
        });
        Assert.Equal(HttpStatusCode.BadRequest, updated.StatusCode);
        using var check = _factory.Services.CreateScope();
        var stored = await check.ServiceProvider.GetRequiredService<MovieDbContext>().Images.SingleAsync();
        Assert.EndsWith("photo.png", stored.Path);
    }

    /// <summary>テストリソースを破棄します。</summary>
    public void Dispose()
    {
        _factory.Dispose();
        Directory.Delete(_root, true);
    }
}
