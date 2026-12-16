using DotNext;
using MovieRegister.Domain;
using MovieRegister.MovieRegisterApi.Dto;

namespace MovieRegister.Services;

/// <summary>
/// 映画登録フローの調停役。
/// </summary>
public interface IMovieRegistrationOrchestrator
{
	/// <summary>
	/// 外部 ID をもとに映画登録を実行する。
	/// </summary>
	/// <param name="externalMovieId">対象の外部 ID。</param>
	/// <param name="cancellationToken">キャンセル トークン。</param>
	/// <param name="duplicateMode">同一映画が既に登録されている場合の処理モード。</param>
	/// <returns>登録結果（タイトルとスキップ有無を含む）。</returns>
	Task<RegisterMovieResult> RegisterAsync(ExternalMovieId externalMovieId, CancellationToken cancellationToken, DuplicateHandlingMode duplicateMode = DuplicateHandlingMode.Skip);

	/// <summary>通常の映画登録を実行し、放送予定タスクと作成結果を関連付ける。</summary>
	Task<Result<RegisterMovieResult>> RegisterBroadcastMovieAsync(ExternalMovieId externalMovieId, CancellationToken cancellationToken);

	/// <summary>
	/// <see cref="MovieImportDto"/> をもとに映画登録を実行する。
	/// </summary>
	/// <param name="dto">インポートする映画データ。</param>
	/// <param name="cancellationToken">キャンセル トークン。</param>
	/// <param name="duplicateMode">同一映画が既に登録されている場合の処理モード。</param>
	/// <param name="masterResolver">同一の JSON インポート内で共有するマスタ ID 解決処理。</param>
	/// <returns>登録結果（タイトル、スキップ有無、登録された映画 ID を含む）。</returns>
	Task<RegisterMovieResult> RegisterFromDtoAsync(
		MovieImportDto dto, CancellationToken cancellationToken,
		DuplicateHandlingMode duplicateMode = DuplicateHandlingMode.Skip, MovieImportMasterResolver? masterResolver = null);

	/// <summary>
	/// <see cref="MovieImportDto"/> をもとに既存映画データをアップデートする。
	/// 映画が登録されていない場合はスキップする。画像データは更新しない。
	/// </summary>
	/// <param name="dto">アップデートする映画データ。</param>
	/// <param name="cancellationToken">キャンセル トークン。</param>
	/// <param name="masterResolver">同一の JSON インポート内で共有するマスタ ID 解決処理。</param>
	Task UpdateFromDtoAsync(
		MovieImportDto dto, CancellationToken cancellationToken, MovieImportMasterResolver? masterResolver = null);
}

/// <summary>
/// 外部映画 ID。
/// </summary>
/// <param name="Provider">外部サービス。</param>
/// <param name="ExternalId">外部 ID。</param>
/// <param name="ContentType">コンテンツ種別。</param>
public sealed record ExternalMovieId(ExternalProvider Provider, string ExternalId, ExternalContentType ContentType = ExternalContentType.Movie);

/// <summary>
/// 同一映画が既に登録されている場合の処理モード。
/// </summary>
public enum DuplicateHandlingMode
{
	/// <summary>
	/// 既に登録済みの場合は登録をスキップする。
	/// </summary>
	Skip = 0,

	/// <summary>
	/// 既に登録済みの場合は、空でない新しい値で既存データを更新する。
	/// </summary>
	Update = 1,

	/// <summary>外部 ID が一致する既存作品の未登録項目を補完する。</summary>
	FillMissing = 2
}

/// <summary>
/// 外部コンテンツ種別。
/// </summary>
public enum ExternalContentType
{
	/// <summary>
	/// 映画。
	/// </summary>
	Movie = 0,

	/// <summary>
	/// TV。
	/// </summary>
	Tv = 1
}

/// <summary>
/// 映画登録の結果。
/// </summary>
/// <param name="Title">登録またはスキップされた映画のオリジナルタイトル。</param>
/// <param name="IsSkipped">既に登録済みのためスキップされた場合は <see langword="true"/>。</param>
/// <param name="MovieId">登録された映画の ID。スキップまたは失敗の場合は <see langword="null"/>。</param>
public sealed record RegisterMovieResult(string Title, bool IsSkipped, long? MovieId = null);
