using System.Collections.Generic;
using System.Threading.Tasks;
using DotNext;
using MovieRegistry.Catalog.API.Application.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    public interface IMovieService
    {
        Task<Result<MoviesList>> GetMoviesAsync(int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, int? genreId = null, int? seriesId = null, Guid? userId = null, bool ownedOnly = false, bool wishlistOnly = false, long? tagId = null);
        Task<Result<MovieDetailDto>> GetMovieByIdAsync(long id);
        Task<Result<MovieDetailDto>> GetMovieCoreDetailAsync(long id);
        Task<Result<MovieExternalReviewScoresDto>> GetMovieReviewScoresAsync(long id);
        Task<Result<MovieWatchProvidersResponseDto>> GetMovieWatchProvidersAsync(long id);
        Task<Result<MoviesList>> SearchMoviesByTitleAsync(string query, int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, Guid? userId = null, bool ownedOnly = false, bool wishlistOnly = false, long? tagId = null);
        Task<Result<MovieDetailDto>> AddMovieAsync(MovieCreateDto dto);
        Task<Result<MovieDetailDto>> UpdateMovieAsync(MovieUpdateDto dto);
        Task<Result<bool>> DeleteMovieAsync(long id);
        Task<Result<MovieDetailDto>> GetMovieByExternalIdAsync(ExternalProvider provider, string externalId);

        /// <summary>
        /// 複数の外部IDに対応する映画の内部IDを単一クエリで一括取得します。
        /// 戻り値は「外部ID → 映画内部ID」のマッピングです。見つからなかった外部IDはマッピングに含まれません。
        /// </summary>
        Task<Result<Dictionary<string, long>>> GetMovieIdsByExternalIdsAsync(ExternalProvider provider, IEnumerable<string> externalIds);

        /// <summary>
        /// 映画の基本情報（邦題・原題・公開日・上映時間・製作国・言語・ジャンル・シリーズ・説明）のみを更新します。
        /// クレジット・外部ID・画像・タグには影響しません。SeriesIds が null の場合はシリーズ関連を保持します。
        /// 成功時は更新後の <see cref="MovieDetailDto"/> を返します。
        /// </summary>
        Task<Result<MovieDetailDto>> UpdateMovieBasicInfoAsync(long id, MovieBasicInfoUpdateDto dto);

        /// <summary>
        /// 映画にクレジットを1件追加します。
        /// 人物が存在しない場合・Role=Cast で役名が空白の場合はバリデーション失敗、
        /// 同一（PersonId, Role）のクレジットが既に存在する場合は競合の Result を返します。
        /// 成功時は更新後の <see cref="MovieDetailDto"/> を返します。
        /// </summary>
        Task<Result<MovieDetailDto>> AddCreditAsync(long movieId, MovieCreditInputDto dto);

        /// <summary>
        /// 複合キー（MovieId, PersonId, Role）で特定したクレジットを削除します。
        /// 映画またはクレジットが存在しない場合は KeyNotFoundException を含む Result を返します。
        /// </summary>
        Task<Result<bool>> RemoveCreditAsync(long movieId, long personId, CreditRole role);

        /// <summary>
        /// 映画に外部サービスIDを1件追加します。URL はプロバイダーと外部IDからバックエンドで生成します。
        /// 同一プロバイダーの外部IDが既に登録済みの場合は競合の Result を返します。
        /// 成功時は更新後の <see cref="MovieDetailDto"/> を返します。
        /// </summary>
        Task<Result<MovieDetailDto>> AddExternalIdAsync(long movieId, ExternalServiceIdRegisterDTO dto);

        /// <summary>
        /// 指定した映画に紐付く外部サービスIDを削除します。
        /// 映画が存在しない場合・外部IDが当該映画に紐付かない場合は KeyNotFoundException を含む Result を返します。
        /// </summary>
        Task<Result<bool>> RemoveExternalIdAsync(long movieId, long externalServiceIdId);
    }
}
