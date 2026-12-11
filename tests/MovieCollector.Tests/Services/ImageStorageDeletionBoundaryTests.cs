using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MovieRegistry.Catalog.API.Application.FileStorage;

namespace MovieCollector.Tests.Services;

/// <summary>古い画像参照が残っていても保存層の外へ削除が及ばないことを検証します。</summary>
public sealed class ImageStorageDeletionBoundaryTests
{
    /// <summary>公開URLの設定により、プロキシ配下とバックグラウンドでも同じ画像を扱えます。</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConfiguredPublicUrlWorksWithoutMatchingRequest(bool hasProxyRequest)
    {
        var root = Path.Combine(Path.GetTempPath(), "image-public-url-" + Guid.NewGuid());
        Directory.CreateDirectory(Path.Combine(root, "images"));
        try
        {
            var env = new Mock<IWebHostEnvironment>();
            env.SetupGet(e => e.WebRootPath).Returns(root);
            var context = hasProxyRequest ? new DefaultHttpContext() : null;
            if (context is not null) { context.Request.Scheme = "http"; context.Request.Host = new HostString("internal", 8080); }
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["LocalFileStorage:PublicBaseUrl"] = "https://public.example/catalog" }).Build();
            var storage = new LocalFileStorageService(NullLogger<LocalFileStorageService>.Instance, env.Object,
                new HttpContextAccessor { HttpContext = context }, config);
            using var content = new MemoryStream([1, 2, 3]);
            var url = await storage.UploadImageAsync(content, "movies/1/photo.png", "image/png");
            Assert.Equal("https://public.example/catalog/images/movies/1/photo.png", url);
            Assert.False(await storage.DeleteImageAsync("https://foreign.example/catalog/images/movies/1/photo.png"));
            Assert.False(await storage.DeleteImageAsync("https://public.example/other/images/movies/1/photo.png"));
            Assert.True(await storage.DeleteImageAsync(url!));
            Assert.False(File.Exists(Path.Combine(root, "images", "movies", "1", "photo.png")));
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>相対パスの逸脱と異なるホストの参照を拒否します。</summary>
    [Theory]
    [InlineData("../canary.txt")]
    [InlineData("..\\canary.txt")]
    [InlineData("https://localhost/images/%2e%2e/canary.txt")]
    [InlineData("https://other.invalid/images/canary.txt")]
    [InlineData("file:///images/canary.txt")]
    public async Task LocalStorageRejectsUntrustedPaths(string path)
    {
        var root = Path.Combine(Path.GetTempPath(), "image-delete-" + Guid.NewGuid());
        Directory.CreateDirectory(Path.Combine(root, "images"));
        var canary = Path.Combine(root, "canary.txt");
        await File.WriteAllTextAsync(canary, "original");
        try
        {
            var env = new Mock<IWebHostEnvironment>();
            env.SetupGet(e => e.WebRootPath).Returns(root);
            var context = new DefaultHttpContext();
            context.Request.Scheme = "https";
            context.Request.Host = new HostString("localhost");
            var storage = new LocalFileStorageService(NullLogger<LocalFileStorageService>.Instance, env.Object,
                new HttpContextAccessor { HttpContext = context });
            Assert.False(await storage.DeleteImageAsync(path));
            Assert.Equal("original", await File.ReadAllTextAsync(canary));
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>別アカウントや別コンテナの URL を設定済みコンテナのキーとして解釈しません。</summary>
    [Theory]
    [InlineData("https://other.blob.core.windows.net/images/movies/1/photo.png")]
    [InlineData("https://trusted.blob.core.windows.net/other/movies/1/photo.png")]
    [InlineData("https://trusted.blob.core.windows.net/images/%2e%2e/secret")]
    [InlineData("../secret")]
    public async Task BlobStorageRejectsForeignReferences(string path)
    {
        var container = new Mock<BlobContainerClient>();
        container.SetupGet(c => c.Uri).Returns(new Uri("https://trusted.blob.core.windows.net/images"));
        var service = new Mock<BlobServiceClient>();
        service.Setup(s => s.GetBlobContainerClient("images")).Returns(container.Object);
        var config = new ConfigurationBuilder().Build();
        var storage = new BlobStorageService(service.Object, config, NullLogger<BlobStorageService>.Instance);
        Assert.False(await storage.DeleteImageAsync(path));
        container.Verify(c => c.GetBlobClient(It.IsAny<string>()), Times.Never);
    }

    /// <summary>相対キーのエスケープ文字をデコードして別のBlobを削除しません。</summary>
    [Theory]
    [InlineData("movies/1/photo%2Fother.png")]
    [InlineData("movies/1/%2e%2e/photo.png")]
    public async Task BlobStoragePreservesLiteralRelativeKey(string key)
    {
        var blob = new Mock<BlobClient>();
        blob.Setup(b => b.DeleteIfExistsAsync(It.IsAny<DeleteSnapshotsOption>(), It.IsAny<BlobRequestConditions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response.FromValue(true, Mock.Of<Response>()));
        var container = new Mock<BlobContainerClient>();
        container.SetupGet(c => c.Uri).Returns(new Uri("https://trusted.blob.core.windows.net/images"));
        container.Setup(c => c.GetBlobClient(key)).Returns(blob.Object);
        var service = new Mock<BlobServiceClient>();
        service.Setup(s => s.GetBlobContainerClient("images")).Returns(container.Object);
        var storage = new BlobStorageService(service.Object, new ConfigurationBuilder().Build(), NullLogger<BlobStorageService>.Instance);
        Assert.True(await storage.DeleteImageAsync(key));
        container.Verify(c => c.GetBlobClient(key), Times.Once);
        container.Verify(c => c.GetBlobClient(It.Is<string>(value => value != key)), Times.Never);
    }

    /// <summary>正しいコンテナ内の画像は従来どおり削除できます。</summary>
    [Fact]
    public async Task BlobStorageDeletesOwnedImage()
    {
        var blob = new Mock<BlobClient>();
        blob.Setup(b => b.DeleteIfExistsAsync(It.IsAny<DeleteSnapshotsOption>(), It.IsAny<BlobRequestConditions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Response.FromValue(true, Mock.Of<Response>()));
        var container = new Mock<BlobContainerClient>();
        container.SetupGet(c => c.Uri).Returns(new Uri("https://trusted.blob.core.windows.net/images"));
        container.Setup(c => c.GetBlobClient("movies/1/photo.png")).Returns(blob.Object);
        var service = new Mock<BlobServiceClient>();
        service.Setup(s => s.GetBlobContainerClient("images")).Returns(container.Object);
        var storage = new BlobStorageService(service.Object, new ConfigurationBuilder().Build(), NullLogger<BlobStorageService>.Instance);
        Assert.True(await storage.DeleteImageAsync("https://trusted.blob.core.windows.net/images/movies/1/photo.png"));
    }
}

