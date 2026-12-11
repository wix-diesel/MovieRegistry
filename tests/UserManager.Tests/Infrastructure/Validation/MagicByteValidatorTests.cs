using FluentAssertions;
using UserManager.API.Infrastructure.Validation;

namespace UserManager.Tests.Infrastructure.Validation;

public class MagicByteValidatorTests
{
    // JPEG シグネチャ: FF D8 FF
    private static Stream JpegStream() => new MemoryStream(
        [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01]);

    // PNG シグネチャ: 89 50 4E 47 0D 0A 1A 0A
    private static Stream PngStream() => new MemoryStream(
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D]);

    // BMP シグネチャ: 42 4D
    private static Stream BmpStream() => new MemoryStream(
        [0x42, 0x4D, 0x36, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x36, 0x00]);

    // WebP シグネチャ: bytes 0-3 = RIFF、bytes 8-11 = WEBP
    private static Stream WebpStream() => new MemoryStream(
        [0x52, 0x49, 0x46, 0x46, 0x24, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50]);

    // 非対応形式（GIF）
    private static Stream GifStream() => new MemoryStream(
        [0x47, 0x49, 0x46, 0x38, 0x39, 0x61, 0x01, 0x00, 0x01, 0x00, 0x00, 0x00]);

    #region IsSupported

    [Fact]
    public void IsSupported_WithJpeg_ReturnsTrue()
    {
        MagicByteValidator.IsSupported(JpegStream()).Should().BeTrue();
    }

    [Fact]
    public void IsSupported_WithPng_ReturnsTrue()
    {
        MagicByteValidator.IsSupported(PngStream()).Should().BeTrue();
    }

    [Fact]
    public void IsSupported_WithBmp_ReturnsTrue()
    {
        MagicByteValidator.IsSupported(BmpStream()).Should().BeTrue();
    }

    [Fact]
    public void IsSupported_WithWebp_ReturnsTrue()
    {
        MagicByteValidator.IsSupported(WebpStream()).Should().BeTrue();
    }

    [Fact]
    public void IsSupported_WithGif_ReturnsFalse()
    {
        MagicByteValidator.IsSupported(GifStream()).Should().BeFalse();
    }

    [Fact]
    public void IsSupported_WithEmptyStream_ReturnsFalse()
    {
        MagicByteValidator.IsSupported(new MemoryStream()).Should().BeFalse();
    }

    #endregion

    #region DetectContentType

    [Fact]
    public void DetectContentType_WithJpeg_ReturnsImageJpeg()
    {
        MagicByteValidator.DetectContentType(JpegStream()).Should().Be("image/jpeg");
    }

    [Fact]
    public void DetectContentType_WithPng_ReturnsImagePng()
    {
        MagicByteValidator.DetectContentType(PngStream()).Should().Be("image/png");
    }

    [Fact]
    public void DetectContentType_WithBmp_ReturnsImageBmp()
    {
        MagicByteValidator.DetectContentType(BmpStream()).Should().Be("image/bmp");
    }

    [Fact]
    public void DetectContentType_WithWebp_ReturnsImageWebp()
    {
        MagicByteValidator.DetectContentType(WebpStream()).Should().Be("image/webp");
    }

    [Fact]
    public void DetectContentType_WithUnsupportedFormat_ReturnsNull()
    {
        MagicByteValidator.DetectContentType(GifStream()).Should().BeNull();
    }

    [Fact]
    public void DetectContentType_WithEmptyStream_ReturnsNull()
    {
        MagicByteValidator.DetectContentType(new MemoryStream()).Should().BeNull();
    }

    [Fact]
    public void DetectContentType_ResetsStreamPosition()
    {
        var stream = JpegStream();
        _ = MagicByteValidator.DetectContentType(stream);
        stream.Position.Should().Be(0);
    }

    #endregion
}
