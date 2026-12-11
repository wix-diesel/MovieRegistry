using Microsoft.AspNetCore.Http;
using SkiaSharp;

namespace MovieCollector.Tests.Services;

internal static class ImageUploadTestData
{
    internal static byte[] CreateBytes(string contentType, int width = 4, int height = 3)
    {
        if (contentType == "image/bmp")
        {
            return Convert.FromBase64String("Qk1OAAAAAAAAADYAAAAoAAAAAgAAAAMAAAABABgAAAAAABgAAADEDgAAxA4AAAAAAAAAAAAAAAD/AAD/AAAAAP8AAP8AAAAA/wAA/wAA");
        }

        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        bitmap.Erase(new SKColor(120, 80, 200, contentType == "image/jpeg" ? (byte)255 : (byte)100));
        using var image = SKImage.FromBitmap(bitmap);
        var format = contentType switch
        {
            "image/jpeg" => SKEncodedImageFormat.Jpeg,
            "image/webp" => SKEncodedImageFormat.Webp,
            _ => SKEncodedImageFormat.Png,
        };
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    internal static IFormFile CreateFile(string contentType, string name = "image.png", byte[]? bytes = null)
    {
        bytes ??= CreateBytes(contentType);
        return new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", name)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType,
        };
    }
}

internal static class ImageUploadProcessorTestAdapter
{
    internal static async Task<MemoryStream> ConvertAsync(this MovieRegistry.ImageProcessing.ImageUploadProcessor processor,
        IFormFile file, CancellationToken cancellationToken = default)
    {
        if (file.Length <= 0 || file.Length > MovieRegistry.ImageProcessing.ImageUploadLimits.MaxFileBytes)
            throw new ArgumentException("無効なサイズ");
        await using var input = file.OpenReadStream();
        return await processor.ConvertAsync(input, file.Length, file.ContentType, cancellationToken);
    }
}
