namespace MovieRegister.Options;

/// <summary>画像を取得してよいホストの設定です。</summary>
public sealed class ImageDownloadSecurityOptions
{
    /// <summary>HTTPS の標準ポートで取得を許可するホスト。ワイルドカードは使用できません。</summary>
    public string[] AllowedHosts { get; set; } = ["image.tmdb.org"];
}
