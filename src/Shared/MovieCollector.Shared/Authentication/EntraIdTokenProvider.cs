using Microsoft.Extensions.Options;
using Microsoft.Identity.Client;
using MovieRegister.Options;

namespace MovieRegister.Services;

/// <summary>
/// Microsoft Entra ID のクライアント資格情報フローを使って M2M アクセス トークンを取得するプロバイダー。
/// </summary>
public class EntraIdTokenProvider : IEntraIdTokenProvider
{
	private readonly IConfidentialClientApplication _app;
	private readonly string[] _scopes;

	/// <summary>
	/// <see cref="EntraIdTokenProvider"/> の新しいインスタンスを生成する。
	/// </summary>
	public EntraIdTokenProvider(IOptions<AzureAdOptions> options)
		: this(options.Value, null)
	{
	}

	internal EntraIdTokenProvider(AzureAdOptions opt, IConfidentialClientApplication? application)
	{
		ValidateOptions(opt, "M2M");

		var authority = $"{opt.Instance.TrimEnd('/')}/{opt.TenantId}";
		_app = application ?? ConfidentialClientApplicationBuilder
			.Create(opt.ClientId)
			.WithClientSecret(opt.ClientSecret)
			.WithAuthority(new Uri(authority))
			.Build();
		_scopes = [opt.Scope];
	}

	internal static void ValidateOptions(AzureAdOptions options, string section)
	{
		if (!Guid.TryParse(options.TenantId, out _) || !Guid.TryParse(options.ClientId, out _) ||
			string.IsNullOrWhiteSpace(options.ClientSecret))
			throw new ArgumentException($"{section} の TenantId / ClientId / ClientSecret を設定してください。");
		if (!Uri.TryCreate(options.Instance, UriKind.Absolute, out var instance) || instance.Scheme != "https" ||
			!string.IsNullOrEmpty(instance.UserInfo) || !string.IsNullOrEmpty(instance.Query) || !string.IsNullOrEmpty(instance.Fragment))
			throw new ArgumentException($"{section}:Instance には HTTPS の authority が必要です。");
		if (string.IsNullOrWhiteSpace(options.Scope) || options.Scope.Any(char.IsWhiteSpace) || !Uri.TryCreate(options.Scope, UriKind.Absolute, out var scope) ||
			!scope.AbsolutePath.EndsWith("/.default", StringComparison.Ordinal) ||
			!string.IsNullOrEmpty(scope.Query) || !string.IsNullOrEmpty(scope.Fragment) || !string.IsNullOrEmpty(scope.UserInfo))
			throw new ArgumentException($"{section}:Scope は対象 resource 一つの /.default を指定してください。");
	}

	/// <summary>
	/// アクセス トークンを取得する。トークンは MSAL によりキャッシュされる。
	/// </summary>
	public async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
	{
		var result = await _app
			.AcquireTokenForClient(_scopes)
			.ExecuteAsync(cancellationToken);
		return result.AccessToken;
	}
}
