namespace MovieRegister.Options;

/// <summary>送信先ごとに分離した Entra CCF 接続設定。</summary>
public sealed class M2MClientOptions : AzureAdOptions
{
    /// <summary>認証を既定で有効にした接続設定を生成する。</summary>
    public M2MClientOptions() => Enabled = true;

    /// <summary>対象 API の絶対ベース URL。</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>開発・検証環境で指定の Docker 接続先への HTTP を許可する。</summary>
    public bool AllowLocalDockerHttp { get; set; }
}
