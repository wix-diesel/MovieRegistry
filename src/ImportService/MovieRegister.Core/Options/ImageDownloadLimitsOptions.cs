namespace MovieRegister.Options;

/// <summary>画像取得の容量と総時間を制限する設定です。</summary>
public sealed class ImageDownloadLimitsOptions
{
    /// <summary>取得できる最大バイト数。アップロード先の上限である10 MiB以下を指定します。</summary>
    public int MaxBytes { get; set; } = 10 * 1024 * 1024;

    /// <summary>接続・ヘッダー・本文の取得を含む総時間の上限です。</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);
}
