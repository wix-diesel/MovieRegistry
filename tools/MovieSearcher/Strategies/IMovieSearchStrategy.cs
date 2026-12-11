namespace MovieSearcher.Strategies;

/// <summary>
/// 映画を検索するための戦略インターフェース（Strategyパターン）。
/// </summary>
public interface IMovieSearchStrategy
{
	/// <summary>
	/// 検索結果の外部 ID に対応する CSV 列名。
	/// </summary>
	string ExternalIdColumnName { get; }

	/// <summary>
	/// 映画タイトルで検索し、一意に特定できた場合はその外部 ID を返す。
	/// 複数ヒットまたはゼロヒットの場合は <c>null</c> を返す。
	/// </summary>
	/// <param name="title">検索する映画タイトル。</param>
	/// <param name="cancellationToken">キャンセル トークン。</param>
	/// <returns>一意に特定できた場合の外部 ID。それ以外は <c>null</c>。</returns>
	Task<string?> SearchUniqueIdAsync(string title, CancellationToken cancellationToken);
}
