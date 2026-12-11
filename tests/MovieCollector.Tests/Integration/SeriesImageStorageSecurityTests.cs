using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Integration;

/// <summary>シリーズ画像の保存先を実際の HTTP 経路で検証します。</summary>
public sealed class SeriesImageStorageSecurityTests : IDisposable
{
    private readonly MovieCollectorApiFactory _factory = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "series-image-security-" + Guid.NewGuid());

    /// <summary>テスト専用の保存先と DB を準備します。</summary>
    public SeriesImageStorageSecurityTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "images"));
        _factory.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath = _root;
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        db.Database.EnsureCreated();
        db.Series.Add(new Series { Id = 1, Name = "テスト用" });
        db.SaveChanges();
    }

    /// <summary>親ディレクトリを含む元の名前でも、既存ファイルを上書きしません。</summary>
    [Theory]
    [InlineData("../canary.json")]
    [InlineData("..\\canary.json")]
    public async Task UploadUsesGeneratedKey(string fileName)
    {
        var target = Path.Combine(_root, "canary.json");
        await File.WriteAllTextAsync(target, "original");
        using var client = _factory.CreateTestClient("Writer");
        using var first = await client.PostAsync("/api/v1/series/1/image", CreateForm(fileName));
        using var second = await client.PostAsync("/api/v1/series/1/image", CreateForm(fileName));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("original", await File.ReadAllTextAsync(target));
        var files = Directory.GetFiles(Path.Combine(_root, "images", "series", "1"));
        Assert.Equal(2, files.Length);
        Assert.All(files, path => Assert.Matches(@"^[a-f0-9]{32}\.png$", Path.GetFileName(path)));
    }

    /// <summary>不存在のシリーズに対してファイルを作成しません。</summary>
    [Fact]
    public async Task MissingSeriesDoesNotWriteFiles()
    {
        using var client = _factory.CreateTestClient("Writer");
        using var response = await client.PostAsync("/api/v1/series/999/image", CreateForm("image.png"));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "images"), "*", SearchOption.AllDirectories));
    }

    /// <summary>画像拡張子だけで HTML を画像として公開しません。</summary>
    [Fact]
    public async Task ImageExtensionDoesNotPermitHtmlContentType()
    {
        using var client = _factory.CreateTestClient("Writer");
        using var response = await client.PostAsync("/api/v1/series/1/image", CreateForm("image.jpg", "text/html"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(Directory.GetFiles(Path.Combine(_root, "images"), "*", SearchOption.AllDirectories));
    }

    private static MultipartFormDataContent CreateForm(string fileName, string contentType = "image/png")
    {
        var form = new MultipartFormDataContent();
        var body = new ByteArrayContent(Encoding.UTF8.GetBytes("test-image"));
        body.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(body, "file", fileName);
        return form;
    }

    /// <summary>テスト用リソースを破棄します。</summary>
    public void Dispose()
    {
        _factory.Dispose();
        Directory.Delete(_root, true);
    }
}
