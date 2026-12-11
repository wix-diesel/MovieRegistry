using System.Net;
using Microsoft.Extensions.Options;
using MovieRegister.Options;
using MovieRegister.Services;

namespace MovieRegister.Tests.Services;

/// <summary>画像取得の URL・IP 制限と名前解決後の接続を検証します。</summary>
public sealed class SafeImageDownloadHandlerTests
{
    /// <summary>IDN・大文字・空白・末尾ドットを同じホストとして照合します。</summary>
    [Theory]
    [InlineData("  IMAGE.TMDB.ORG.  ", "https://image.tmdb.org/photo.png")]
    [InlineData("例え.テスト", "https://xn--r8jz45g.xn--zckzah/photo.png")]
    [InlineData("xn--r8jz45g.xn--zckzah", "https://例え.テスト/photo.png")]
    public async Task ConfiguredHostsAreCanonicalized(string allowedHost, string url)
    {
        using var handler = new SafeImageDownloadHandler(Microsoft.Extensions.Options.Options.Create(new ImageDownloadSecurityOptions { AllowedHosts = [allowedHost] }));
        handler.InnerHandler!.Dispose();
        var transport = new RecordingHandler();
        handler.InnerHandler = transport;
        using var client = new HttpClient(handler);
        using var response = await client.GetAsync(url);
        Assert.Equal(1, transport.Requests);
    }

    /// <summary>正規化してもURL全体・ポート・ワイルドカードやIP指定は許可しません。</summary>
    [Theory]
    [InlineData("https://image.tmdb.org")]
    [InlineData("image.tmdb.org:443")]
    [InlineData("*.tmdb.org")]
    [InlineData("127.0.0.1")]
    public void InvalidConfiguredHostsAreRejected(string allowedHost) => Assert.Throws<ArgumentException>(() =>
        new SafeImageDownloadHandler(Microsoft.Extensions.Options.Options.Create(new ImageDownloadSecurityOptions { AllowedHosts = [allowedHost] })));

    /// <summary>許可されたHTTPSホスト以外はネットワークに送信しません。</summary>
    [Theory]
    [InlineData("http://image.tmdb.org/image.png")]
    [InlineData("https://127.0.0.1/image.png")]
    [InlineData("https://image.tmdb.org.evil.invalid/image.png")]
    [InlineData("https://image.tmdb.org:8443/image.png")]
    [InlineData("https://user@image.tmdb.org/image.png")]
    [InlineData("https://image.tmdb.org/image.png#fragment")]
    [InlineData("https://169.254.169.254/image.png")]
    public async Task RejectsUnsafeUrlsBeforeSending(string url)
    {
        using var handler = new SafeImageDownloadHandler(Microsoft.Extensions.Options.Options.Create(new ImageDownloadSecurityOptions()));
        handler.InnerHandler!.Dispose();
        var transport = new RecordingHandler();
        handler.InnerHandler = transport;
        using var client = new HttpClient(handler);
        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(url));
        Assert.Equal(0, transport.Requests);
    }

    /// <summary>許可されたホストへの要求を送り、リダイレクト応答は画像として受け入れません。</summary>
    [Fact]
    public async Task AllowedHostUsesNonRedirectingTransport()
    {
        using var handler = new SafeImageDownloadHandler(Microsoft.Extensions.Options.Options.Create(new ImageDownloadSecurityOptions()));
        var sockets = Assert.IsType<SocketsHttpHandler>(handler.InnerHandler);
        Assert.False(sockets.AllowAutoRedirect);
        Assert.False(sockets.UseProxy);
        sockets.Dispose();
        var transport = new RecordingHandler { Status = HttpStatusCode.Redirect };
        handler.InnerHandler = transport;
        using var client = new HttpClient(handler);
        var downloader = new HttpImageDownloader(client);
        await Assert.ThrowsAsync<HttpRequestException>(() => downloader.DownloadAsync("https://image.tmdb.org/image.png", CancellationToken.None));
        Assert.Equal(1, transport.Requests);
    }

    /// <summary>IPv4・IPv6・IPv4埋込みアドレスの非公開範囲を拒否します。</summary>
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.1")]
    [InlineData("172.16.0.1")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.100.100.200")]
    [InlineData("168.63.129.16")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    [InlineData("2001:db8::1")]
    [InlineData("2002:7f00:1::")]
    public void RejectsNonPublicAddresses(string address) => Assert.False(SafeImageDownloadHandler.IsPublicAddress(IPAddress.Parse(address)));

    /// <summary>公開IPだけを許可し、混在する内部IPがあれば接続しません。</summary>
    [Fact]
    public async Task MixedDnsAnswersAreRejected()
    {
        var connected = false;
        await Assert.ThrowsAsync<HttpRequestException>(async () => await SafeImageDownloadHandler.ConnectToValidatedAddressAsync(
            new DnsEndPoint("image.tmdb.org", 443),
            (_, _) => ValueTask.FromResult(new[] { IPAddress.Parse("8.8.8.8"), IPAddress.Loopback }),
            (_, _, _) => { connected = true; return ValueTask.FromResult<Stream>(new MemoryStream()); }, CancellationToken.None));
        Assert.False(connected);
    }

    /// <summary>名前解決は一度だけ行い、検証したIP自体を接続処理へ渡します。</summary>
    [Fact]
    public async Task ConnectionIsPinnedToValidatedAddress()
    {
        var resolutions = 0;
        IPAddress? connected = null;
        var expected = IPAddress.Parse("2606:4700:4700::1111");
        using var stream = await SafeImageDownloadHandler.ConnectToValidatedAddressAsync(new DnsEndPoint("image.tmdb.org", 443),
            (_, _) => { resolutions++; return ValueTask.FromResult(new[] { expected }); },
            (address, _, _) => { connected = address; return ValueTask.FromResult<Stream>(new MemoryStream()); }, CancellationToken.None);
        Assert.Equal(1, resolutions);
        Assert.Equal(expected, connected);
    }

    private sealed class RecordingHandler : HttpMessageHandler
    {
        /// <summary>実際に送信された要求数です。</summary>
        public int Requests { get; private set; }
        /// <summary>検証用の応答ステータスです。</summary>
        public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new ByteArrayContent([1, 2, 3]) });
        }
    }
}

