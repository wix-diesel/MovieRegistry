using System.Collections.Generic;
using System.Threading.Tasks;
using MovieRegistry.Catalog.API.Application.Common;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// 映画エンティティに対するリポジトリインターフェイス。
    /// 基本的な CRUD 操作を非同期で提供します。
    /// </summary>
    public interface IMovieRepository
    {
        /// <summary>所有一括登録に必要な映画と外部 ID をまとめて取得します。</summary>
        Task<List<Movie>> GetOwnershipImportCandidatesAsync(long[] movieIds, string[] tmdbIds, string[] imdbIds);

        /// <summary>
        /// 映画を範囲指定して取得します。フィルタ条件に一致する総件数も同時に返します。
        /// </summary>
        /// <param name="skip">スキップする件数（オフセット）。既定値は 0。</param>
        /// <param name="take">取得する最大件数。既定値は 50。</param>
        /// <param name="sortBy">ソート基準フィールド。title または releasedDate。</param>
        /// <param name="sortOrder">ソート順序。asc または desc。</param>
        /// <param name="genreId">ジャンルIDでのフィルタ。null の場合はフィルタしない。</param>
        /// <param name="seriesId">シリーズIDでのフィルタ。null の場合はフィルタしない。</param>
        /// <param name="userId">reviewScore ソート・所有/Wishlist フィルタ用ユーザーID。null の場合はレビュー・所有・Wishlist 情報を使用しない。</param>
        /// <param name="ownedOnly">true の場合、userId が所有している映画のみに絞り込む。</param>
        /// <param name="wishlistOnly">true の場合、userId が Wishlist に登録している映画のみに絞り込む。sortBy=wishlistedAt はこのフィルタが有効なときのみ使用できる。</param>
        /// <param name="tagId">タグIDでのフィルタ。null の場合はフィルタしない。</param>
        Task<PagedResult<Movie>> GetMoviesAsync(int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, int? genreId = null, int? seriesId = null, Guid? userId = null, bool ownedOnly = false, bool wishlistOnly = false, long? tagId = null);

        /// <summary>
        /// 指定された ID の映画を取得します。見つからない場合は実装で例外を投げることが想定されます。
        /// </summary>
        Task<Movie> GetMovieByIdAsync(long id);

        /// <summary>
        /// 指定された ID の映画のコア詳細を取得します。
        /// 外部レビュースコアと配信情報は含めません。
        /// </summary>
        Task<Movie> GetMovieCoreByIdAsync(long id);

        /// <summary>
        /// 指定された ID の映画に紐づく外部レビュースコアだけを取得します。
        /// </summary>
        Task<IReadOnlyList<MovieReviewScore>> GetMovieReviewScoresByIdAsync(long id);

        /// <summary>
        /// 指定された ID の映画に紐づく配信情報だけを取得します。
        /// </summary>
        Task<MovieWatchProviderSnapshot> GetMovieWatchProvidersByIdAsync(long id);

        /// <summary>
        /// 新しい映画を追加します。保存後のエンティティを返します。
        /// </summary>
        Task<Movie> AddMovieAsync(Movie movie);

        /// <summary>
        /// 既存の映画を更新します。更新後のエンティティを返します。
        /// </summary>
        Task<Movie> UpdateMovieAsync(Movie movie);

        /// <summary>
        /// 指定した ID の映画を削除します。
        /// </summary>
        Task DeleteMovieAsync(long id);

        /// <summary>
        /// 映画とジャンルの関連を更新します。
        /// </summary>
        Task SetMovieGenresAsync(long movieId, IEnumerable<int> genreIds);

        /// <summary>
        /// 映画とシリーズの関連を更新します。
        /// </summary>
        Task SetMovieSeriesAsync(long movieId, IEnumerable<int> seriesIds);

        /// <summary>
        /// 映画とタグの関連を更新します。
        /// </summary>
        Task SetMovieTagsAsync(long movieId, IEnumerable<long> tagIds);

        /// <summary>
        /// 映画と制作会社の関連を更新します。
        /// </summary>
        Task SetMovieProductionCompaniesAsync(long movieId, IEnumerable<int> productionCompanyIds);

        /// <summary>
        /// 映画の画像を指定された内容で置き換えます（既存を削除して新規を挿入）。
        /// </summary>
        Task SetMovieImagesAsync(long movieId, IEnumerable<Image> images);

        /// <summary>
        /// 映画の外部IDを指定された内容で置き換えます（既存を削除して新規を挿入）。
        /// </summary>
        Task SetMovieExternalIdsAsync(long movieId, IEnumerable<ExternalServiceId> externalIds);

        /// <summary>
        /// 映画のクレジットを指定された内容で置き換えます（既存を削除して新規を挿入）。
        /// </summary>
        Task SetMovieCreditsAsync(long movieId, IEnumerable<MovieCredit> credits);

        /// <summary>
        /// タイトル（原題または邦題）で映画を検索します。ヒット件数も同時に返します。
        /// </summary>
        /// <param name="query">検索クエリ（部分一致）</param>
        /// <param name="skip">スキップする件数（オフセット）。既定値は 0。</param>
        /// <param name="take">取得する最大件数。既定値は 50。</param>
        /// <param name="sortBy">ソート基準フィールド。title, releasedDate, id, createdAt のいずれか。</param>
        /// <param name="sortOrder">ソート順序。asc または desc。</param>
        /// <param name="userId">reviewScore ソート・所有/Wishlist フィルタ用ユーザーID。null の場合はレビュー・所有・Wishlist 情報を使用しない。</param>
        /// <param name="ownedOnly">true の場合、userId が所有している映画のみに絞り込む。</param>
        /// <param name="wishlistOnly">true の場合、userId が Wishlist に登録している映画のみに絞り込む。sortBy=wishlistedAt はこのフィルタが有効なときのみ使用できる。</param>
        /// <param name="tagId">タグIDでのフィルタ。null の場合はフィルタしない。</param>
        Task<PagedResult<Movie>> SearchMoviesByTitleAsync(string query, int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, Guid? userId = null, bool ownedOnly = false, bool wishlistOnly = false, long? tagId = null);

        /// <summary>
        /// 外部プロバイダーIDを使用して映画を取得します。見つからない場合は例外を投げます。
        /// </summary>
        /// <param name="provider">外部プロバイダー（例：Tmdb, Imdb）</param>
        /// <param name="externalId">外部サービス側のID</param>
        Task<Movie> GetMovieByExternalIdAsync(ExternalProvider provider, string externalId);

        /// <summary>
        /// 複数の外部IDに対応する映画の内部IDを一括取得します。
        /// 戻り値は「外部ID → 映画内部ID」のマッピングです。見つからなかった外部IDはマッピングに含まれません。
        /// </summary>
        /// <param name="provider">外部プロバイダー（例：Tmdb, Imdb）</param>
        /// <param name="externalIds">外部サービス側のIDリスト</param>
        Task<Dictionary<string, long>> GetMovieIdsByExternalIdsAsync(ExternalProvider provider, IEnumerable<string> externalIds);

        /// <summary>
        /// 指定 ID の人物が存在するかを確認します。
        /// </summary>
        Task<bool> PersonExistsAsync(long personId);

        /// <summary>
        /// 映画にクレジットを1件追加します。
        /// </summary>
        Task AddCreditAsync(MovieCredit credit);

        /// <summary>
        /// 複合キー（MovieId, PersonId, Role）で特定したクレジットを削除します。
        /// 削除した場合は true、存在しない場合は false を返します。
        /// </summary>
        Task<bool> RemoveCreditAsync(long movieId, long personId, CreditRole role);

        /// <summary>
        /// 映画に外部サービスIDを1件追加します。
        /// </summary>
        Task AddExternalIdAsync(ExternalServiceId externalServiceId);

        /// <summary>
        /// 指定した映画に紐付く外部サービスIDを削除します。
        /// 削除した場合は true、存在しないか映画に紐付かない場合は false を返します。
        /// </summary>
        Task<bool> RemoveExternalIdAsync(long movieId, long externalServiceIdId);

        /// <summary>
        /// 指定した映画に画像レコードを作成します（Path は後から更新します）。
        /// 映画が存在しない場合は KeyNotFoundException をスローします。
        /// </summary>
        /// <param name="movieId">登録対象の映画 ID。</param>
        /// <param name="source">画像の保存元。</param>
        /// <param name="description">画像の種別（"poster" / "backdrop" 等）を表す説明。任意。</param>
        Task<Image> CreateMovieImageAsync(long movieId, ImageSource source, string? description = null);

        /// <summary>
        /// 指定した画像レコードの Path を更新します。
        /// </summary>
        Task UpdateImagePathAsync(long imageId, string path);

        /// <summary>
        /// 指定した画像レコードの Description（種別）を更新します。
        /// 存在しない場合は KeyNotFoundException をスローします。
        /// </summary>
        Task UpdateImageDescriptionAsync(long imageId, string? description);

        /// <summary>
        /// 指定した映画に紐付く画像を取得します。存在しないか映画に紐付かない場合は null を返します。
        /// </summary>
        Task<Image?> GetMovieImageByIdAsync(long movieId, long imageId);

        /// <summary>
        /// 指定した画像レコードを削除します（ストレージロールバック用）。
        /// </summary>
        Task DeleteImageByIdAsync(long imageId);

        /// <summary>
        /// 指定した映画に紐付く外部サービスID一覧を取得します（キャッシュ無効化用）。
        /// </summary>
        Task<List<ExternalServiceId>> GetExternalIdsByMovieIdAsync(long movieId);
    }
}
