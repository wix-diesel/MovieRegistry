namespace MovieRegistry.Import.API.Application.Services;

/// <summary>
/// ペイロードファイルストレージの設定オプション。
/// </summary>
public sealed class PayloadStorageOptions
{
    /// <summary>ペイロード JSON ファイルを保存するベースディレクトリのパス。</summary>
    public string BasePath { get; set; } = Path.Combine(Path.GetTempPath(), "MovieRegister", "Payloads");
}
