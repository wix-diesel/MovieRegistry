namespace MovieRegistry.Catalog.API.Application.Services;

/// <summary>ネイティブデコーダーを使用しないアップロード時の検査。</summary>
public static class RawImageUpload
{
    /// <summary>申告形式と実際のバイト数を検査します。内容の検証は分離した Function が担当します。</summary>
    public static async Task<MemoryStream> ReadAsync(IFormFile file, CancellationToken cancellationToken = default)
    {
        if (file.Length <= 0 || file.Length > ImageUploadLimits.MaxFileBytes ||
            file.ContentType.ToLowerInvariant() is not ("image/jpeg" or "image/png" or "image/bmp" or "image/webp"))
            throw new ArgumentException("画像は JPEG / PNG / BMP / WebP の空でない 10 MiB 以下のファイルにしてください。");
        var result = new MemoryStream((int)file.Length);
        try
        {
            await using var input = file.OpenReadStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length,
                ImageUploadLimits.MaxFileBytes + 1L - result.Length)), cancellationToken)) > 0)
            {
                if (result.Length + read > ImageUploadLimits.MaxFileBytes) throw new ArgumentException("画像サイズが上限を超えています。");
                result.Write(buffer, 0, read);
            }
            if (result.Length != file.Length) throw new ArgumentException("ファイルの実サイズが申告値と一致しません。");
            result.Position = 0;
            return result;
        }
        catch { result.Dispose(); throw; }
    }
}
