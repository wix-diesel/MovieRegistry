namespace Microsoft.Extensions.Hosting;

internal sealed class EntraM2MSettings
{
    /// <summary>Microsoft 公開クラウドの固定エンドポイント。</summary>
    public string Instance { get; set; } = "";
    /// <summary>許可 tenant の GUID。</summary>
    public string TenantId { get; set; } = "";
    /// <summary>対象 API のアプリケーション ID。</summary>
    public string ResourceClientId { get; set; } = "";
    /// <summary>実トークンで確認した単一 audience。</summary>
    public string Audience { get; set; } = "";
    /// <summary>実トークンで確認した 1.0 または 2.0。</summary>
    public string TokenVersion { get; set; } = "";
    /// <summary>固定 tenant と version に対応する issuer。</summary>
    public string ValidIssuer { get; set; } = "";
    /// <summary>app だけを許可する。</summary>
    public string RequiredIdtyp { get; set; } = "";
    /// <summary>permission ごとの caller ClientId。空集合は拒否する。</summary>
    public Dictionary<string, string[]> PermissionClientAllowlist { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Register 専用のタスク照会 caller。</summary>
    public string[] TaskCallerClientIds { get; set; } = [];

    internal string CallerClaim => TokenVersion == "1.0" ? "appid" : "azp";
    internal string Authority => $"{Instance}{TenantId}" + (TokenVersion == "2.0" ? "/v2.0" : "");
    internal string MetadataAddress => Authority + "/.well-known/openid-configuration";

    internal void Validate()
    {
        var issuer = TokenVersion == "1.0" ? $"https://sts.windows.net/{TenantId}/" : $"{Instance}{TenantId}/v2.0";
        if (Instance != "https://login.microsoftonline.com/" || !IsId(TenantId) || !IsId(ResourceClientId) ||
            TokenVersion is not ("1.0" or "2.0") || ValidIssuer != issuer || RequiredIdtyp != "app" ||
            string.IsNullOrWhiteSpace(Audience) || Audience.Any(c => char.IsWhiteSpace(c) || c is '<' or '>') ||
            PermissionClientAllowlist.Any(pair => pair.Key is not (ApplicationPermissions.CatalogImport or
                ApplicationPermissions.UserAuthorizationCheck or ApplicationPermissions.ClaimsReconcile or ApplicationPermissions.ImportTaskVerify) ||
                pair.Value is null || pair.Value.Any(id => !IsId(id))) ||
            TaskCallerClientIds.Any(id => !IsId(id) ||
                !PermissionClientAllowlist.TryGetValue(ApplicationPermissions.UserAuthorizationCheck, out var allowed) ||
                !allowed.Contains(id, StringComparer.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException("EntraM2M の固定 tenant、resource、issuer、version、permission/caller 設定を確認してください。");
        }
    }

    internal static bool IsId(string? value) => Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty;
}
