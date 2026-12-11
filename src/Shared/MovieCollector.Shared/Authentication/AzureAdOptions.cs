namespace MovieRegister.Options;

/// <summary>
/// Microsoft Entra ID (Azure AD) の M2M 認証設定。
/// </summary>
public class AzureAdOptions
{
	/// <summary>
	/// Microsoft Entra ID のインスタンス URL（例: https://login.microsoftonline.com/）。
	/// </summary>
	public string Instance { get; set; } = "https://login.microsoftonline.com/";

	/// <summary>
	/// テナント ID。
	/// </summary>
	public string TenantId { get; set; } = string.Empty;

	/// <summary>
	/// クライアント ID（アプリケーション ID）。
	/// </summary>
	public string ClientId { get; set; } = string.Empty;

	/// <summary>
	/// クライアント シークレット。
	/// </summary>
	public string ClientSecret { get; set; } = string.Empty;

	/// <summary>
	/// アクセス トークンの取得に使用するスコープ（例: api://&lt;client-id&gt;/.default）。
	/// </summary>
	public string Scope { get; set; } = string.Empty;

	/// <summary>
	/// 認証が有効かどうか。無効化は開発・検証時の従来モードだけで許可する。
	/// </summary>
	public bool Enabled { get; set; } = false;
}
