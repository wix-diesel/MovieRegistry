namespace MovieRegistry.Catalog.API.Application.Services;

/// <summary>
/// 画像アップロードと変換に適用するリソース上限。
/// </summary>
public static class ImageUploadLimits
{
    /// <summary>入力と出力の最大サイズ（10 MiB）。</summary>
    public const int MaxFileBytes = 10 * 1024 * 1024;

    /// <summary>multipart の付帯情報を含むリクエスト全体の最大サイズ。</summary>
    public const int MaxRequestBytes = 11 * 1024 * 1024;

    /// <summary>画像の幅または高さの最大値。</summary>
    public const int MaxDimension = 8192;

    /// <summary>展開前に検査する最大画素数。</summary>
    public const long MaxPixels = 20_000_000;

    /// <summary>プロセス内で同時に処理する画像の最大数。</summary>
    public const int MaxConcurrentUploads = 2;

    /// <summary>アップロード用の同時実行制限ポリシー名。</summary>
    public const string PolicyName = "image-uploads";

    /// <summary>保存時の MIME タイプ。</summary>
    public const string OutputContentType = "image/webp";
}
