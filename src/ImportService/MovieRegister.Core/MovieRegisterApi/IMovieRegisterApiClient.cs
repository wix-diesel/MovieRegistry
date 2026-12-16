using MovieCollector.Shared.DTOs;
using MovieRegister.MovieRegisterApi.Dto;

namespace MovieRegister.MovieRegisterApi;

/// <summary>
/// 内部カタログ API との通信クライアントのインターフェース。
/// </summary>
public interface IMovieRegisterApiClient
{
	/// <summary>
	/// ジャンル一覧を取得する。
	/// </summary>
	Task<IReadOnlyList<GenreDto>> GetGenresAsync(CancellationToken cancellationToken);

	/// <summary>
	/// ジャンルを登録する。
	/// </summary>
	Task<GenreDto> CreateGenreAsync(string name, CancellationToken cancellationToken);

	/// <summary>
	/// 複数のジャンルを一括登録する。
	/// </summary>
	Task<IReadOnlyList<GenreDto>> CreateGenresAsync(IEnumerable<string> names, CancellationToken cancellationToken);

	/// <summary>
	/// シリーズ一覧を取得する。
	/// </summary>
	Task<IReadOnlyList<SeriesDto>> GetSeriesAsync(CancellationToken cancellationToken);

	/// <summary>
	/// シリーズを登録する。
	/// </summary>
	Task<SeriesDto> CreateSeriesAsync(SeriesDto dto, CancellationToken cancellationToken);

	/// <summary>
	/// 人物を登録する。
	/// </summary>
	Task<PersonDetailDto> CreatePersonAsync(PersonRegisterDto dto, CancellationToken cancellationToken);

	/// <summary>
	/// 複数の人物を一括登録する。
	/// </summary>
	Task<IReadOnlyList<PersonDetailDto>> CreatePersonsAsync(IEnumerable<PersonRegisterDto> dtos, CancellationToken cancellationToken);

	/// <summary>
	/// 人物を検索する。
	/// </summary>
	Task<PersonSummaryDto?> SearchPersonAsync(string personName, CancellationToken cancellationToken);

	/// <summary>TMDB 人物 ID に対応する内部 ID を一括取得する。</summary>
	Task<Dictionary<string, long>> GetPersonIdsByTmdbIdsAsync(IEnumerable<string> ids, CancellationToken cancellationToken);

	/// <summary>TMDB ID が未登録で、名前が一致する人物の内部 ID を取得する。</summary>
	Task<long?> FindPersonIdWithoutTmdbIdAsync(string name, CancellationToken cancellationToken);

	/// <summary>
	/// 映画を登録する。
	/// </summary>
	Task<MovieDetailDto> CreateMovieAsync(MovieCreateDto dto, CancellationToken cancellationToken);

	/// <summary>放送予定のタスクに作成結果を記録し、映画を登録する。</summary>
	Task<MovieDetailDto> CreateBroadcastMovieAsync(MovieCreateDto dto, CancellationToken cancellationToken);

	/// <summary>
	/// 映画データをアップデートする。画像データは更新しない。
	/// </summary>
	/// <param name="id">アップデート対象の映画 ID。</param>
	/// <param name="dto">アップデート内容。</param>
	/// <param name="cancellationToken">キャンセル トークン。</param>
	Task<MovieDetailDto> UpdateMovieAsync(long id, MovieUpdateRequestDto dto, CancellationToken cancellationToken);

	/// <summary>既存映画の未登録項目を補完する。</summary>
	Task<MovieDetailDto> FillMissingMovieAsync(long id, MovieUpdateRequestDto dto, CancellationToken cancellationToken);

	/// <summary>
	/// 外部プロバイダー ID で映画を検索する。見つからない場合は null を返す。
	/// </summary>
	Task<MovieDetailDto?> GetMovieByExternalIdAsync(string provider, string externalId, CancellationToken cancellationToken);

	/// <summary>
	/// 映画 ID で映画詳細を取得する。見つからない場合は null を返す。
	/// </summary>
	Task<MovieDetailDto?> GetMovieByIdAsync(long id, CancellationToken cancellationToken);

	/// <summary>
	/// タイトルで映画を検索する。
	/// </summary>
	Task<MoviesList> SearchMoviesByTitleAsync(string title, CancellationToken cancellationToken);

	/// <summary>
	/// 映画に画像ファイルをアップロードする。
	/// </summary>
	/// <param name="movieId">映画 ID。</param>
	/// <param name="content">画像のバイナリ データ。</param>
	/// <param name="fileName">ファイル名。</param>
	/// <param name="contentType">コンテンツ タイプ。</param>
	/// <param name="cancellationToken">キャンセル トークン。</param>
	Task UploadMovieImageAsync(long movieId, byte[] content, string fileName, string contentType, CancellationToken cancellationToken);

	/// <summary>
	/// 人物に画像ファイルをアップロードする。
	/// </summary>
	/// <param name="personId">人物 ID。</param>
	/// <param name="content">画像のバイナリ データ。</param>
	/// <param name="fileName">ファイル名。</param>
	/// <param name="contentType">コンテンツ タイプ。</param>
	/// <param name="cancellationToken">キャンセル トークン。</param>
	Task UploadPersonImageAsync(long personId, byte[] content, string fileName, string contentType, CancellationToken cancellationToken);

	/// <summary>
	/// 制作会社一覧を取得する。
	/// </summary>
	Task<IReadOnlyList<ProductionCompanyDto>> GetProductionCompaniesAsync(CancellationToken cancellationToken);

	/// <summary>
	/// 制作会社を登録する。
	/// </summary>
	Task<ProductionCompanyDto> CreateProductionCompanyAsync(string name, CancellationToken cancellationToken);

	/// <summary>
	/// 複数の制作会社を一括登録する。
	/// </summary>
	Task<IReadOnlyList<ProductionCompanyDto>> CreateProductionCompaniesAsync(IEnumerable<string> names, CancellationToken cancellationToken);

	/// <summary>
	/// タグ一覧を取得する。
	/// </summary>
	Task<IReadOnlyList<TagDto>> GetTagsAsync(CancellationToken cancellationToken);

	/// <summary>
	/// タグを登録する。
	/// </summary>
	Task<TagDto> CreateTagAsync(string name, CancellationToken cancellationToken);

	/// <summary>
	/// 複数のタグを一括登録する。
	/// </summary>
	Task<IReadOnlyList<TagDto>> CreateTagsAsync(IEnumerable<string> names, CancellationToken cancellationToken);
}
