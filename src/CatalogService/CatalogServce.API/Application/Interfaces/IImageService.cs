using DotNext;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    /// <summary>
    /// 人物・映画画像の保存・登録・削除を担うサービスのインターフェース。
    /// </summary>
    public interface IImageService
    {
        /// <summary>
        /// アップロードされたファイルをストレージに保存し、DB に画像レコードを登録します。
        /// </summary>
        /// <param name="personId">登録対象の人物 ID。</param>
        /// <param name="file">アップロードされたファイル。</param>
        /// <returns>登録した画像の <see cref="ImageDto"/>。失敗時はエラーを含む Result。</returns>
        Task<Result<ImageDto>> SaveFromFileAsync(long personId, Microsoft.AspNetCore.Http.IFormFile file);

        /// <summary>
        /// 外部サービスの画像 URL を DB に登録します（ファイルのコピーは行いません）。
        /// </summary>
        /// <param name="personId">登録対象の人物 ID。</param>
        /// <param name="url">外部サービスの画像 URL。</param>
        /// <returns>登録した画像の <see cref="ImageDto"/>。失敗時はエラーを含む Result。</returns>
        Task<Result<ImageDto>> SaveExternalUrlAsync(long personId, string url);

        /// <summary>
        /// アップロードされたファイルをストレージに保存し、指定した映画に画像レコードを登録します。
        /// </summary>
        /// <param name="movieId">登録対象の映画 ID。</param>
        /// <param name="file">アップロードされたファイル。</param>
        /// <param name="description">画像の種別（"poster" / "backdrop" 等）を表す説明。任意。</param>
        /// <returns>登録した画像の <see cref="ImageDto"/>。失敗時はエラーを含む Result。</returns>
        Task<Result<ImageDto>> SaveMovieImageFromFileAsync(long movieId, Microsoft.AspNetCore.Http.IFormFile file, string? description = null);

        /// <summary>
        /// 外部サービスの画像 URL を指定した映画に登録します（ファイルのコピーは行いません）。
        /// </summary>
        /// <param name="movieId">登録対象の映画 ID。</param>
        /// <param name="url">外部サービスの画像 URL。</param>
        /// <param name="description">画像の種別（"poster" / "backdrop" 等）を表す説明。任意。</param>
        /// <returns>登録した画像の <see cref="ImageDto"/>。失敗時はエラーを含む Result。</returns>
        Task<Result<ImageDto>> SaveMovieExternalUrlAsync(long movieId, string url, string? description = null);

        /// <summary>
        /// 指定した映画の画像の種別（Description）を更新します。
        /// </summary>
        /// <param name="movieId">対象の映画 ID。</param>
        /// <param name="imageId">更新する画像 ID。</param>
        /// <param name="description">画像の種別（"poster" / "backdrop" 等）を表す説明。null または空文字で未指定に戻せます。</param>
        /// <returns>更新後の画像の <see cref="ImageDto"/>。失敗時はエラーを含む Result。</returns>
        Task<Result<ImageDto>> UpdateMovieImageDescriptionAsync(long movieId, long imageId, string? description);

        /// <summary>
        /// 指定した映画の画像を削除します。
        /// ストレージ管理画像（LocalStorage）の場合はストレージ上のファイルも削除します。
        /// </summary>
        /// <param name="movieId">対象の映画 ID。</param>
        /// <param name="imageId">削除する画像 ID。</param>
        /// <returns>成功時は true。失敗時はエラーを含む Result。</returns>
        Task<Result<bool>> DeleteMovieImageAsync(long movieId, long imageId);
    }
}
