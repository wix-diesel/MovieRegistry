using System.Net;
using MovieRegister.Options;
using MovieRegister.Services;

namespace MovieRegister.Tests.Services;

/// <summary>宣言された長さに依存しない容量制限と本文の時間制限を検証します。</summary>
public sealed class HttpImageDownloaderLimitsTests
{
    /// <summary>Content-Lengthで上限超過が分かる場合は本文を読みません。</summary>
    [Fact]
    public async Task DeclaredOversizeIsRejectedBeforeReading()
    {
        using var stream = new TestStream(new byte[64]);
        using var client = CreateClient(stream, 64);
        var downloader = CreateDownloader(client, 16);
        await Assert.ThrowsAsync<InvalidDataException>(() => downloader.DownloadAsync("https://images.example/photo.png", CancellationToken.None));
        Assert.Equal(0, stream.BytesRead);
        Assert.True(stream.WasDisposed);
    }

    /// <summary>長さの無い応答も、上限を超えた最初のバイトで中断します。</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(1L)]
    public async Task StreamedOversizeIsBounded(long? declaredLength)
    {
        using var stream = new TestStream(new byte[64]);
        using var client = CreateClient(stream, declaredLength);
        var downloader = CreateDownloader(client, 16);
        await Assert.ThrowsAsync<InvalidDataException>(() => downloader.DownloadAsync("https://images.example/photo.png", CancellationToken.None));
        Assert.Equal(17, stream.BytesRead);
        Assert.True(stream.WasDisposed);
    }

    /// <summary>上限ちょうどの画像は内容を変更せず取得できます。</summary>
    [Fact]
    public async Task ExactLimitSucceeds()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        using var client = CreateClient(new TestStream(bytes), null);
        var result = await CreateDownloader(client, 4).DownloadAsync("https://images.example/photo.png", CancellationToken.None);
        Assert.Equal(bytes, result.Content);
        Assert.Equal("photo.png", result.FileName);
    }

    /// <summary>ヘッダー受信後に本文が止まっても、総時間で中断します。</summary>
    [Fact]
    public async Task StalledBodyTimesOutWithoutHostCancellation()
    {
        using var stream = new TestStream(new byte[1], stall: true);
        using var client = CreateClient(stream, null);
        using var hostCancellation = new CancellationTokenSource();
        var downloader = CreateDownloader(client, 16, TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAsync<TimeoutException>(() => downloader.DownloadAsync("https://images.example/photo.png", hostCancellation.Token));
        Assert.False(hostCancellation.IsCancellationRequested);
        Assert.True(stream.WasDisposed);
    }

    /// <summary>呼出元のキャンセルは時間切れへ変換せず伝播します。</summary>
    [Fact]
    public async Task CallerCancellationRemainsCancellation()
    {
        using var client = CreateClient(new TestStream(new byte[1], stall: true), null);
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateDownloader(client, 16).DownloadAsync("https://images.example/photo.png", cancellation.Token));
    }

    private static HttpImageDownloader CreateDownloader(HttpClient client, int maxBytes, TimeSpan? timeout = null) => new(client,
        Microsoft.Extensions.Options.Options.Create(new ImageDownloadLimitsOptions { MaxBytes = maxBytes, Timeout = timeout ?? TimeSpan.FromSeconds(5) }));

    private static HttpClient CreateClient(Stream stream, long? declaredLength)
    {
        var content = new StreamContent(stream);
        content.Headers.ContentLength = declaredLength;
        return new HttpClient(new ResponseHandler(new HttpResponseMessage(HttpStatusCode.OK) { Content = content }));
    }

    private sealed class ResponseHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        /// <inheritdoc />
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(response);
    }

    private sealed class TestStream(byte[] bytes, bool stall = false) : MemoryStream(bytes)
    {
        /// <inheritdoc />
        public override bool CanSeek => false;
        /// <summary>実際に読み取られたバイト数です。</summary>
        public int BytesRead { get; private set; }
        /// <summary>読取り後にストリームを解放したかを示します。</summary>
        public bool WasDisposed { get; private set; }
        /// <inheritdoc />
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (stall) await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            var read = await base.ReadAsync(buffer, cancellationToken);
            BytesRead += read;
            return read;
        }
        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
            base.Dispose(disposing);
        }
    }
}
