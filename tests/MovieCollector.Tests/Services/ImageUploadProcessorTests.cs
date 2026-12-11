using System.Buffers.Binary;
using Microsoft.AspNetCore.Http;
using Moq;
using MovieRegistry.ImageProcessing;
using SkiaSharp;

namespace MovieCollector.Tests.Services;

/// <summary>実画像による変換と不正入力の拒否を検証する。</summary>
public sealed class ImageUploadProcessorTests : IDisposable
{
    private readonly ImageUploadProcessor _processor = new();

    /// <summary>対応形式を WebP に変換し、寸法と透過を維持する。</summary>
    [Theory]
    [InlineData("image/jpeg", 4)]
    [InlineData("image/png", 4)]
    [InlineData("image/bmp", 2)]
    [InlineData("image/webp", 4)]
    public async Task SupportedImagesBecomeWebp(string contentType, int width)
    {
        using var output = await _processor.ConvertAsync(ImageUploadTestData.CreateFile(contentType));
        using var codec = SKCodec.Create(output);
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        Assert.Equal(width, codec.Info.Width);
        Assert.Equal(3, codec.Info.Height);
        using var bitmap = SKBitmap.Decode(codec);
        if (contentType is "image/png" or "image/webp")
        {
            Assert.InRange(bitmap.GetPixel(0, 0).Alpha, (byte)90, (byte)110);
        }
    }

    /// <summary>申告 MIME と実データの不一致や偽装された非画像を拒否する。</summary>
    [Theory]
    [InlineData("image/jpeg")]
    [InlineData("image/bmp")]
    [InlineData("image/webp")]
    [InlineData("image/svg+xml")]
    [InlineData("image/gif")]
    public async Task MismatchedOrUnsupportedContentTypeIsRejected(string contentType)
    {
        var file = ImageUploadTestData.CreateFile(contentType, bytes: ImageUploadTestData.CreateBytes("image/png"));
        await Assert.ThrowsAsync<ArgumentException>(() => _processor.ConvertAsync(file));
    }

    /// <summary>JPEG と偽装した SVG・HTML・破損画像を受け入れない。</summary>
    [Theory]
    [InlineData("<svg xmlns='http://www.w3.org/2000/svg'/>")]
    [InlineData("<html><script>alert(1)</script></html>")]
    [InlineData("invalid image")]
    public async Task NonImagePayloadIsRejected(string payload)
    {
        var file = ImageUploadTestData.CreateFile("image/jpeg", "image.jpg", System.Text.Encoding.UTF8.GetBytes(payload));
        await Assert.ThrowsAsync<ArgumentException>(() => _processor.ConvertAsync(file));
    }

    /// <summary>空ファイルとサイズ超過はストリームを開く前に拒否する。</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(ImageUploadLimits.MaxFileBytes + 1)]
    public async Task InvalidDeclaredSizeDoesNotOpenStream(long length)
    {
        var file = new Mock<IFormFile>();
        file.SetupGet(f => f.Length).Returns(length);
        await Assert.ThrowsAsync<ArgumentException>(() => _processor.ConvertAsync(file.Object));
        file.Verify(f => f.OpenReadStream(), Times.Never);
    }

    /// <summary>申告サイズを信用せず実際に読み取るバイト数にも上限を適用する。</summary>
    [Theory]
    [InlineData(10)]
    [InlineData(ImageUploadLimits.MaxFileBytes + 1)]
    public async Task ActualSizeCannotBypassLimit(int actualSize)
    {
        var file = new Mock<IFormFile>();
        file.SetupGet(f => f.Length).Returns(1);
        file.SetupGet(f => f.ContentType).Returns("image/png");
        file.Setup(f => f.OpenReadStream()).Returns(new MemoryStream(new byte[actualSize]));
        await Assert.ThrowsAsync<ArgumentException>(() => _processor.ConvertAsync(file.Object));
    }

    /// <summary>巨大な寸法や画素数を持つ BMP はピクセル確保前に拒否する。</summary>
    [Theory]
    [InlineData(8193, 1)]
    [InlineData(1, 8193)]
    [InlineData(5000, 5000)]
    [InlineData(int.MaxValue, int.MaxValue)]
    public async Task OversizedDimensionsAreRejected(int width, int height)
    {
        var bytes = ImageUploadTestData.CreateBytes("image/bmp");
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(18, 4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(22, 4), height);
        var file = ImageUploadTestData.CreateFile("image/bmp", bytes: bytes);
        await Assert.ThrowsAsync<ArgumentException>(() => _processor.ConvertAsync(file));
    }

    /// <summary>ヘッダーだけ読める途中で切れた画像も保存しない。</summary>
    [Theory]
    [InlineData("image/jpeg")]
    [InlineData("image/png")]
    [InlineData("image/webp")]
    [InlineData("image/bmp")]
    public async Task TruncatedImageIsRejected(string contentType)
    {
        var bytes = ImageUploadTestData.CreateBytes(contentType);
        var file = ImageUploadTestData.CreateFile(contentType, bytes: bytes[..(bytes.Length / 2)]);
        await Assert.ThrowsAsync<ArgumentException>(() => _processor.ConvertAsync(file));
    }

    /// <summary>アニメーション WebP と APNG を拒否する。</summary>
    [Theory]
    [InlineData("image/webp", "UklGRuQAAABXRUJQVlA4WAoAAAASAAAAAQAAAgAAQU5JTQYAAAAAAAAAAABBTk1GWgAAAAAAAAAAAAEAAAIAAGQAAAJBTFBIBwAAAABkZGRkZGQAVlA4IDIAAAAwAQCdASoCAAMAAUAmJaAAA3AA/vLrf//5sD/28/8EegH//9Lg//6XB//0uD/0pAAAAEFOTUZWAAAAAAAAAAAAAQAAAgAAZAAAAkFMUEgHAAAAAGRkZGRkZABWUDggLgAAADABAJ0BKgIAAwABQCYloAADcAD++1Xj//9Lg//6XB//0uD/0uD/+tXlV6yroAA=")]
    [InlineData("image/png", "iVBORw0KGgoAAAANSUhEUgAAAAIAAAADCAYAAAC56t6BAAAACGFjVEwAAAACAAAAAPONk3AAAAAaZmNUTAAAAAAAAAACAAAAAwAAAAAAAAAAAAEACgAAUa8H6AAAABZJREFUeJxj/M/AkMLAwMDAxAAFcAYAI04Baf8tXx0AAAAaZmNUTAAAAAEAAAACAAAAAwAAAAAAAAAAAAEACgAAytztPAAAABpmZEFUAAAAAnicY2Rg+J/CwMDAwMQABXAGACFQAWk2EQS4AAAAAElFTkSuQmCC")]
    public async Task AnimatedImageIsRejected(string contentType, string base64)
    {
        var file = ImageUploadTestData.CreateFile(contentType, bytes: Convert.FromBase64String(base64));
        await Assert.ThrowsAsync<ArgumentException>(() => _processor.ConvertAsync(file));
    }

    /// <summary>EXIF の全方向を画素へ反映し、元のメタデータを除去する。</summary>
    [Theory]
    [InlineData(1, 0, 0, 32, 16)]
    [InlineData(2, 31, 0, 32, 16)]
    [InlineData(3, 31, 15, 32, 16)]
    [InlineData(4, 0, 15, 32, 16)]
    [InlineData(5, 0, 0, 16, 32)]
    [InlineData(6, 15, 0, 16, 32)]
    [InlineData(7, 15, 31, 16, 32)]
    [InlineData(8, 0, 31, 16, 32)]
    public async Task ExifOrientationIsApplied(byte origin, int redX, int redY, int width, int height)
    {
        using var bitmap = new SKBitmap(32, 16);
        bitmap.Erase(SKColors.Blue);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = SKColors.Red })
        {
            canvas.DrawRect(0, 0, 16, 8, paint);
        }
        using var image = SKImage.FromBitmap(bitmap);
        using var jpeg = image.Encode(SKEncodedImageFormat.Jpeg, 100);
        var raw = jpeg.ToArray();
        byte[] exif = [0xff, 0xe1, 0, 34, 69, 120, 105, 102, 0, 0,
            73, 73, 42, 0, 8, 0, 0, 0, 1, 0, 18, 1, 3, 0, 1, 0, 0, 0, origin, 0, 0, 0, 0, 0, 0, 0];
        byte[] payload = [.. raw[..2], .. exif, .. raw[2..]];
        using var output = await _processor.ConvertAsync(ImageUploadTestData.CreateFile("image/jpeg", bytes: payload));
        var bytes = output.ToArray();
        using var result = SKBitmap.Decode(bytes);
        Assert.Equal(width, result.Width);
        Assert.Equal(height, result.Height);
        Assert.True(result.GetPixel(redX, redY).Red > 200);
        Assert.False(System.Text.Encoding.Latin1.GetString(bytes).Contains("Exif", StringComparison.Ordinal));
    }

    /// <summary>キャンセル後もスロットを解放して後続の変換を受け付ける。</summary>
    [Fact]
    public async Task CancellationReleasesSlot()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _processor.ConvertAsync(ImageUploadTestData.CreateFile("image/png"), cts.Token));
        using var output = await _processor.ConvertAsync(ImageUploadTestData.CreateFile("image/png"));
        Assert.True(output.Length > 0);
    }

    /// <inheritdoc />
    public void Dispose() => _processor.Dispose();

    /// <summary>サービスを直接呼び出した場合も同時変換数を制限する。</summary>
    [Fact]
    public async Task ProcessorDoesNotQueueExcessConversions()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var firstStream = new BlockingStream(ImageUploadTestData.CreateBytes("image/png"), gate.Task);
        using var secondStream = new BlockingStream(ImageUploadTestData.CreateBytes("image/png"), gate.Task);
        var first = _processor.ConvertAsync(CreateBlockingFile(firstStream));
        var second = _processor.ConvertAsync(CreateBlockingFile(secondStream));
        try
        {
            await Task.WhenAll(firstStream.Entered.Task, secondStream.Entered.Task).WaitAsync(TimeSpan.FromSeconds(10));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                _processor.ConvertAsync(ImageUploadTestData.CreateFile("image/png")));
        }
        finally
        {
            gate.TrySetResult();
            foreach (var result in await Task.WhenAll(first, second))
            {
                result.Dispose();
            }
        }
        using var after = await _processor.ConvertAsync(ImageUploadTestData.CreateFile("image/png"));
        Assert.True(after.Length > 0);
    }

    private static IFormFile CreateBlockingFile(Stream stream)
    {
        var file = new Mock<IFormFile>();
        file.SetupGet(f => f.Length).Returns(stream.Length);
        file.SetupGet(f => f.ContentType).Returns("image/png");
        file.Setup(f => f.OpenReadStream()).Returns(stream);
        return file.Object;
    }

    private sealed class BlockingStream(byte[] bytes, Task release) : MemoryStream(bytes)
    {
        /// <summary>読み取り処理への到達を通知する。</summary>
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <inheritdoc />
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Entered.TrySetResult();
            await release.WaitAsync(cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }
}
