namespace MovieSearcher.Strategies;

/// <summary>
/// 映画検索結果を出力するための戦略インターフェース（Strategyパターン）。
/// </summary>
public interface IMovieOutputStrategy
{
	/// <summary>
	/// 映画検索結果を出力する。
	/// </summary>
	/// <param name="title">映画タイトル。</param>
	/// <param name="externalId">外部プロバイダーの ID。取得できなかった場合は <c>null</c>。</param>
	/// <param name="externalIdColumnName">外部 ID の列名。</param>
	void WriteResult(string title, string? externalId, string externalIdColumnName);
}
