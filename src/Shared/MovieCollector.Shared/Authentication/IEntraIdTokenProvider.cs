namespace MovieRegister.Services;

/// <summary>
/// M2M アクセス トークンを取得するプロバイダーのインターフェース。
/// </summary>
public interface IEntraIdTokenProvider
{
	/// <summary>
	/// アクセス トークンを取得する。
	/// </summary>
	Task<string> GetAccessTokenAsync(CancellationToken cancellationToken);
}
