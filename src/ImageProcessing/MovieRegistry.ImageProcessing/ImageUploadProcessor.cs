using System.Buffers.Binary;
using SkiaSharp;

namespace MovieRegistry.ImageProcessing;

/// <summary>
/// 入力サイズ・実形式・画素数を検証してから画像を WebP に再エンコードします。
/// </summary>
public sealed class ImageUploadProcessor : IDisposable
{
    private readonly SemaphoreSlim _slots = new(ImageUploadLimits.MaxConcurrentUploads);

    /// <summary>検証済みの WebP ストリームを返します。入力ストリームの所有権は呼び出し側が保持します。</summary>
    public async Task<MemoryStream> ConvertAsync(Stream source, long length, string contentType, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (length <= 0 || length > ImageUploadLimits.MaxFileBytes)
        {
            throw new ArgumentException("画像は空でない 10 MiB 以下のファイルにしてください。");
        }

        var expectedFormat = contentType.ToLowerInvariant() switch
        {
            "image/jpeg" => SKEncodedImageFormat.Jpeg,
            "image/png" => SKEncodedImageFormat.Png,
            "image/bmp" => SKEncodedImageFormat.Bmp,
            "image/webp" => SKEncodedImageFormat.Webp,
            _ => throw new ArgumentException("jpeg/png/bmp/webp のみアップロードできます。"),
        };

        if (!await _slots.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("画像変換が混み合っています。時間をおいて再試行してください。");
        }

        try
        {
            using var input = new MemoryStream((int)length);

            {
                var buffer = new byte[81920];
                int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(0,
                    (int)Math.Min(buffer.Length, ImageUploadLimits.MaxFileBytes + 1L - input.Length)), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    if (input.Length + read > ImageUploadLimits.MaxFileBytes)
                    {
                        throw new ArgumentException("画像の実サイズが 10 MiB を超えています。");
                    }
                    input.Write(buffer, 0, read);
                }
            }

            if (input.Length != length || !MatchesSignature(input.GetBuffer().AsSpan(0, (int)input.Length), expectedFormat))
            {
                throw new ArgumentException("画像の実データとファイル情報が一致しません。");
            }
            if (expectedFormat == SKEncodedImageFormat.Png)
            {
                ValidateStaticPng(input.GetBuffer().AsSpan(0, (int)input.Length));
            }

            input.Position = 0;
            cancellationToken.ThrowIfCancellationRequested();
            using var codec = SKCodec.Create(input);
            if (codec is null || codec.EncodedFormat != expectedFormat)
            {
                throw new ArgumentException("画像データを読み取れません。");
            }

            var info = codec.Info;
            if (info.Width <= 0 || info.Height <= 0 ||
                info.Width > ImageUploadLimits.MaxDimension || info.Height > ImageUploadLimits.MaxDimension ||
                (long)info.Width * info.Height > ImageUploadLimits.MaxPixels)
            {
                throw new ArgumentException("画像は一辺 8192 px 以下、総画素数 2000 万以下にしてください。");
            }
            if (codec.FrameCount > 1)
            {
                throw new ArgumentException("アニメーション画像には対応していません。");
            }

            using var colorSpace = SKColorSpace.CreateSrgb();
            using var bitmap = new SKBitmap();
            if (!bitmap.TryAllocPixels(new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul, colorSpace)))
            {
                throw new InvalidOperationException("画像変換用メモリを確保できません。");
            }
            if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            {
                throw new ArgumentException("画像データが破損または途中で切れています。");
            }

            cancellationToken.ThrowIfCancellationRequested();
            using var oriented = Orient(bitmap, codec.EncodedOrigin);
            using var image = SKImage.FromBitmap(oriented ?? bitmap);
            using var encoded = image.Encode(SKEncodedImageFormat.Webp, 80);
            if (encoded is null || encoded.Size == 0 || encoded.Size > ImageUploadLimits.MaxFileBytes)
            {
                throw new ArgumentException("変換後の画像を 10 MiB 以下で保存できません。");
            }
            cancellationToken.ThrowIfCancellationRequested();
            return new MemoryStream(encoded.ToArray(), writable: false);
        }
        finally
        {
            _slots.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose() => _slots.Dispose();

    private static void ValidateStaticPng(ReadOnlySpan<byte> bytes)
    {
        var offset = 8;
        while (bytes.Length - offset >= 12)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(bytes.Slice(offset, 4));
            if (length > bytes.Length - offset - 12)
            {
                throw new ArgumentException("PNG のチャンクが途中で切れています。");
            }
            var type = bytes.Slice(offset + 4, 4);
            if (type.SequenceEqual("acTL"u8))
            {
                throw new ArgumentException("アニメーション画像には対応していません。");
            }
            if (type.SequenceEqual("IEND"u8))
            {
                return;
            }
            offset += (int)length + 12;
        }
        throw new ArgumentException("PNG の終端チャンクがありません。");
    }

    private static bool MatchesSignature(ReadOnlySpan<byte> bytes, SKEncodedImageFormat format) => format switch
    {
        SKEncodedImageFormat.Jpeg => bytes.StartsWith(new byte[] { 0xff, 0xd8, 0xff }),
        SKEncodedImageFormat.Png => bytes.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
        SKEncodedImageFormat.Bmp => bytes.StartsWith("BM"u8),
        SKEncodedImageFormat.Webp => bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8),
        _ => false,
    };

    private static SKBitmap? Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        var w = source.Width;
        var h = source.Height;
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            SKEncodedOrigin.LeftBottom => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
            _ => SKMatrix.Identity,
        };
        if (origin == SKEncodedOrigin.TopLeft)
        {
            return null;
        }

        var swapped = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(new SKImageInfo(swapped ? h : w, swapped ? w : h,
            SKColorType.Rgba8888, SKAlphaType.Premul, source.ColorSpace));
        try
        {
            using var canvas = new SKCanvas(result);
            canvas.SetMatrix(matrix);
            using var image = SKImage.FromBitmap(source);
            canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default);
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }
}
