namespace UserManager.API.Application.Services;

/// <summary>招待リンクの宛先と既定期限。</summary>
public sealed class AdminInvitationOptions
{
    /// <summary>招待を受け付ける UI のオリジン。開発ではループバック HTTP も使用できる。</summary>
    public string PublicOrigin { get; set; } = "http://localhost:58366";

    /// <summary>新規発行・再発行の既定有効時間。</summary>
    public int DefaultExpiresInHours { get; set; } = 72;

    internal bool HasValidOrigin() => Uri.TryCreate(PublicOrigin, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)
        && uri.Host.Length > 0 && uri.AbsolutePath == "/" && uri.UserInfo.Length == 0
        && uri.Query.Length == 0 && uri.Fragment.Length == 0;

    internal string CreateUrl(string token) =>
        new Uri(PublicOrigin).GetLeftPart(UriPartial.Authority) + "/invite/accept#token=" + token;
}
