using System.Security.Cryptography;
using System.Text;
using Azure.Storage.Blobs;

namespace UserManager.API.Infrastructure.Storage;

/// <summary>非公開 Blob に配置した文書の版別 Markdown を読み込む。</summary>
public sealed class DocumentMarkdownStorage
{
    private const int MaxBodyBytes = 256 * 1024;
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private readonly BlobContainerClient? _container;

    internal DocumentMarkdownStorage(BlobContainerClient? container) => _container = container;

    internal async Task<(string Body, string Sha256)> ReadAsync(string kind, int version, CancellationToken ct)
    {
        if (_container is null)
            throw new InvalidDataException("文書の Markdown 配信先が設定されていません。");

        var path = FormattableString.Invariant($"{kind.ToLowerInvariant()}/v{version}.md");
        var response = await _container.GetBlobClient(path).DownloadStreamingAsync(cancellationToken: ct);
        await using var content = response.Value.Content;
        var length = response.Value.Details.ContentLength;
        if (length is <= 0 or > MaxBodyBytes)
            throw new InvalidDataException("文書の Markdown は 1 バイト以上 256 KiB 以下にしてください。");

        var bytes = new byte[(int)length];
        await content.ReadExactlyAsync(bytes, ct);
        var bodyBytes = bytes.AsMemory();
        if (bodyBytes.Span.StartsWith(Encoding.UTF8.Preamble))
            bodyBytes = bodyBytes[Encoding.UTF8.Preamble.Length..];

        string body;
        try
        {
            body = Utf8.GetString(bodyBytes.Span);
        }
        catch (DecoderFallbackException error)
        {
            throw new InvalidDataException("文書の Markdown は UTF-8 にしてください。", error);
        }
        if (string.IsNullOrWhiteSpace(body))
            throw new InvalidDataException("文書の Markdown を空欄にできません。");

        return (body, Convert.ToHexString(SHA256.HashData(bytes)));
    }
}
