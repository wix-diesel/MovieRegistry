namespace UserManager.API.Infrastructure.Validation;

/// <summary>
/// ファイル先頭のマジックバイトで画像形式を検証する静的クラス。
/// </summary>
public static class MagicByteValidator
{
    // JPEG: FF D8 FF
    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];
    // PNG: 89 50 4E 47 0D 0A 1A 0A
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    // BMP: 42 4D
    private static readonly byte[] BmpSignature = [0x42, 0x4D];
    // WebP: bytes 0-3 = "RIFF"、bytes 8-11 = "WEBP"
    private static readonly byte[] WebpRiff = [0x52, 0x49, 0x46, 0x46];
    private static readonly byte[] WebpWebp = [0x57, 0x45, 0x42, 0x50];

    /// <summary>
    /// ストリームの先頭バイトを読み取り、サポート対象の形式か検証します。
    /// 検証後にストリーム位置をリセットします。
    /// </summary>
    public static bool IsSupported(Stream stream) => DetectContentType(stream) != null;

    /// <summary>
    /// 形式を検出して Content-Type 文字列を返します。非対応の場合は null を返します。
    /// 検証後にストリーム位置をリセットします。
    /// </summary>
    public static string? DetectContentType(Stream stream)
    {
        if (stream == null || stream.Length < 2)
            return null;

        // WebP 判定には最低 12 バイト必要
        var bufferSize = (int)Math.Min(12, stream.Length);
        var buffer = new byte[bufferSize];
        stream.Position = 0;
        var read = stream.Read(buffer, 0, bufferSize);
        stream.Position = 0;

        if (read < 2)
            return null;

        if (read >= JpegSignature.Length && StartsWith(buffer, JpegSignature))
            return "image/jpeg";

        if (read >= PngSignature.Length && StartsWith(buffer, PngSignature))
            return "image/png";

        if (read >= BmpSignature.Length && StartsWith(buffer, BmpSignature))
            return "image/bmp";

        if (read >= 12 && StartsWith(buffer, WebpRiff) && buffer[8] == WebpWebp[0]
            && buffer[9] == WebpWebp[1] && buffer[10] == WebpWebp[2] && buffer[11] == WebpWebp[3])
            return "image/webp";

        return null;
    }

    private static bool StartsWith(byte[] buffer, byte[] signature)
    {
        if (buffer.Length < signature.Length)
            return false;
        for (var i = 0; i < signature.Length; i++)
        {
            if (buffer[i] != signature[i])
                return false;
        }
        return true;
    }
}
