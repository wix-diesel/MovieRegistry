using MovieRegister.Domain;

namespace MovieRegister.Services;

/// <summary>
/// 外部サービスからコンテンツ情報を取得するための契約。
/// </summary>
public interface IExternalMovieDataProvider
{
	/// <summary>
	/// 対応する外部サービス。
	/// </summary>
	ExternalProvider Provider { get; }

	/// <summary>
	/// コンテンツ情報を取得する。
	/// </summary>
	/// <param name="externalMovieId">外部サービス上のコンテンツ ID。</param>
	/// <param name="contentType">コンテンツ種別。</param>
	/// <param name="cancellationToken">キャンセル トークン。</param>
	/// <returns>取得結果。</returns>
	Task<MovieAggregate> GetMovieAsync(string externalMovieId, CancellationToken cancellationToken, ExternalContentType contentType = ExternalContentType.Movie);
}
