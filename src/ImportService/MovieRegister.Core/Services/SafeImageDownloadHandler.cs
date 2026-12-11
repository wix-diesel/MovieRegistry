using System.Net;
using System.Net.Sockets;
using System.Globalization;
using Microsoft.Extensions.Options;
using MovieRegister.Options;

namespace MovieRegister.Services;

/// <summary>許可された公開ホストへの HTTPS 接続だけを行う画像取得用ハンドラーです。</summary>
public sealed class SafeImageDownloadHandler : DelegatingHandler
{
    private readonly HashSet<string> _allowedHosts;
    private static readonly IPAddress AzurePlatformAddress = IPAddress.Parse("168.63.129.16");

    /// <summary>ホスト制限と接続先 IP の検証を有効にします。</summary>
    public SafeImageDownloadHandler(IOptions<ImageDownloadSecurityOptions> options)
    {
        var hosts = (options.Value.AllowedHosts ?? []).Select(NormalizeHost).ToArray();
        if (hosts.Length == 0 || hosts.Any(host => host is null))
        {
            throw new ArgumentException("画像取得先には有効なホスト名を指定してください。", nameof(options));
        }
        _allowedHosts = hosts.Select(host => host!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        InnerHandler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            // プロキシ側での名前解決によって接続先検証が迂回されることを防ぐ。
            UseProxy = false,
            ConnectCallback = ConnectAsync,
        };
    }

    /// <inheritdoc />
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri;
        if (uri is null || !uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || uri.Port != 443 ||
            uri.HostNameType != UriHostNameType.Dns || !_allowedHosts.Contains(NormalizeHost(uri.IdnHost) ?? string.Empty) ||
            !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment))
        {
            throw new HttpRequestException("許可されていない画像取得先です。");
        }
        return base.SendAsync(request, cancellationToken);
    }

    private ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        if (context.DnsEndPoint.Port != 443 || !_allowedHosts.Contains(NormalizeHost(context.DnsEndPoint.Host) ?? string.Empty))
        {
            throw new HttpRequestException("許可されていない接続先です。");
        }
        return ConnectToValidatedAddressAsync(context.DnsEndPoint,
            (host, token) => new ValueTask<IPAddress[]>(Dns.GetHostAddressesAsync(host, token)),
            ConnectSocketAsync, cancellationToken);
    }

    internal static async ValueTask<Stream> ConnectToValidatedAddressAsync(
        DnsEndPoint endpoint,
        Func<string, CancellationToken, ValueTask<IPAddress[]>> resolve,
        Func<IPAddress, int, CancellationToken, ValueTask<Stream>> connect,
        CancellationToken cancellationToken)
    {
        var addresses = await resolve(endpoint.Host, cancellationToken).ConfigureAwait(false);
        if (addresses.Length == 0 || addresses.Any(address => !IsPublicAddress(address)))
        {
            throw new HttpRequestException("公開ネットワーク以外への画像取得を拒否しました。");
        }

        SocketException? lastError = null;
        foreach (var address in addresses)
        {
            try
            {
                // 検証した IP に直接接続し、接続時の再名前解決を行わない。
                return await connect(address, endpoint.Port, cancellationToken).ConfigureAwait(false);
            }
            catch (SocketException ex) { lastError = ex; }
        }
        throw new HttpRequestException("画像取得先に接続できませんでした。", lastError);
    }

    private static async ValueTask<Stream> ConnectSocketAsync(IPAddress address, int port, CancellationToken cancellationToken)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(address, port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return false;
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] is not (0 or 10 or 127) && bytes[0] < 224 &&
                !(bytes[0] == 100 && bytes[1] is >= 64 and <= 127) &&
                !(bytes[0] == 169 && bytes[1] == 254) &&
                !(bytes[0] == 172 && bytes[1] is >= 16 and <= 31) &&
                !(bytes[0] == 192 && (bytes[1] == 168 || (bytes[1] == 0 && bytes[2] is 0 or 2) || (bytes[1] == 88 && bytes[2] == 99))) &&
                !(bytes[0] == 198 && (bytes[1] is 18 or 19 || (bytes[1] == 51 && bytes[2] == 100))) &&
                !(bytes[0] == 203 && bytes[1] == 0 && bytes[2] == 113) &&
                !address.Equals(AzurePlatformAddress);
        }
        return address.AddressFamily == AddressFamily.InterNetworkV6 && address.ScopeId == 0 &&
            (bytes[0] & 0xe0) == 0x20 &&
            !(bytes[0] == 0x20 && bytes[1] == 0x01 && (bytes[2] < 2 || (bytes[2] == 0x0d && bytes[3] == 0xb8))) &&
            !(bytes[0] == 0x20 && bytes[1] == 0x02);
    }

    private static string? NormalizeHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return null;
        try
        {
            var ascii = new IdnMapping { UseStd3AsciiRules = true }.GetAscii(host.Trim().TrimEnd('.'));
            return Uri.CheckHostName(ascii) == UriHostNameType.Dns ? ascii.ToLowerInvariant() : null;
        }
        catch (ArgumentException) { return null; }
    }
}

