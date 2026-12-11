using System.Net.Http.Headers;
using Microsoft.Extensions.Options;
using MovieRegister.Options;
using MovieRegister.Services;

namespace MovieRegister.MovieRegisterApi;

/// <summary>
/// Microsoft Entra ID の M2M アクセス トークンを HTTP リクエストの Authorization ヘッダーに付与する DelegatingHandler。
/// </summary>
public sealed class EntraIdAuthorizationHandler : DelegatingHandler
{
	private readonly IEntraIdTokenProvider? _tokenProvider;
	private readonly AzureAdOptions _options;
	private readonly Uri? _target;

	/// <summary>
	/// <see cref="EntraIdAuthorizationHandler"/> の新しいインスタンスを生成する。
	/// </summary>
	public EntraIdAuthorizationHandler(IEntraIdTokenProvider? tokenProvider, IOptions<AzureAdOptions> options, Uri? target = null)
	{
		_tokenProvider = tokenProvider;
		_options = options.Value;
		_target = target;
	}

	/// <inheritdoc/>
	protected override async Task<HttpResponseMessage> SendAsync(
		HttpRequestMessage request,
		CancellationToken cancellationToken)
	{
		// 認証が有効な場合のみトークンを付与する
		if (_options.Enabled)
		{
			if (_target is not null && (request.RequestUri is null || !_target.IsBaseOf(request.RequestUri)))
				throw new InvalidOperationException("M2M token を登録した接続先以外へ送信できません。");
			var token = await (_tokenProvider ?? throw new InvalidOperationException("M2M token provider がありません。"))
				.GetAccessTokenAsync(cancellationToken);
			if (string.IsNullOrWhiteSpace(token))
				throw new InvalidOperationException("M2M token を取得できませんでした。");
			request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
		}

		return await base.SendAsync(request, cancellationToken);
	}
}
