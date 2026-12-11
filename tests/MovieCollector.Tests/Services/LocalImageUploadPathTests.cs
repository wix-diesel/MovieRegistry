using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using MovieRegistry.Catalog.API.Application.FileStorage;

namespace MovieCollector.Tests.Services;

/// <summary>保存層自体でアップロード先の逸脱を拒否します。</summary>
public sealed class LocalImageUploadPathTests
{
    /// <summary>不正な相対パスや絶対パスでは書き込みません。</summary>
    [Theory]
    [InlineData("../canary.txt")]
    [InlineData("..\\canary.txt")]
    [InlineData("movies/../canary.txt")]
    [InlineData("/canary.txt")]
    [InlineData("C:\\canary.txt")]
    [InlineData("movies//canary.txt")]
    public async Task InvalidPathsAreRejected(string path)
    {
        var root = Path.Combine(Path.GetTempPath(), "upload-path-" + Guid.NewGuid());
        Directory.CreateDirectory(root);
        try
        {
            var env = new Mock<IWebHostEnvironment>();
            env.SetupGet(e => e.WebRootPath).Returns(root);
            var storage = new LocalFileStorageService(NullLogger<LocalFileStorageService>.Instance, env.Object, new HttpContextAccessor());
            using var stream = new MemoryStream(new byte[] { 1, 2, 3 });
            Assert.Null(await storage.UploadImageAsync(stream, path, "image/png"));
            Assert.Empty(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
