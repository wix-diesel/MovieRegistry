using DotNext;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.DTOs;
using MovieRegistry.Import.API.Domain.Entities;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Services;

namespace MovieRegistry.Import.API.Application.Services;

/// <summary>
/// 映画を一括登録するアプリケーション サービスのインターフェース。
/// サービスの非同期メソッドは <see cref="DotNext.Result{T}"/> を返します。
/// </summary>
public interface IMovieImportApplicationService
{
    /// <summary>
    /// CSV テキストを検証する。"TMDB ID" 列が存在する場合に true を返す。
    /// </summary>
    /// <param name="csvText">検証する CSV テキスト。</param>
    /// <returns>CSV が有効な場合は true、それ以外は false。</returns>
    bool ValidateCsvText(string csvText);

    /// <summary>
    /// 映画データの一覧を検証する。一覧が null でなく 1 件以上の場合に true を返す。
    /// </summary>
    /// <param name="movies">検証する映画データの一覧。</param>
    /// <returns>データが有効な場合は true、それ以外は false。</returns>
    bool ValidateJsonMovies(IEnumerable<MovieImportDto>? movies);

    /// <summary>
    /// CSV テキストからインポートタスクを作成してキューに追加する。
    /// 成功時は作成されたタスク ID を格納した Result を返す。失敗時は例外情報を含む Result を返す。
    /// </summary>
    /// <param name="csvText">CSV テキスト。</param>
    /// <param name="provider">外部プロバイダー。</param>
    /// <param name="requester">確認済みのインポート依頼者。</param>
    /// <param name="duplicateMode">同一映画が既に登録されている場合の処理モード。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <param name="contentType">全件に適用する作品種別。未指定の CSV は各行の Type 列に従う。</param>
    /// <returns>作成されたタスク ID を格納した Result。</returns>
    Task<Result<Guid>> EnqueueCsvImportAsync(string csvText, ExternalProvider provider, ImportTaskRequester requester, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken, ExternalContentType? contentType = null);

    /// <summary>
    /// 映画データの一覧からインポートタスクを作成してキューに追加する。
    /// 成功時は作成されたタスク ID を格納した Result を返す。失敗時は例外情報を含む Result を返す。
    /// </summary>
    /// <param name="movies">登録する映画データの一覧。</param>
    /// <param name="requester">確認済みのインポート依頼者。</param>
    /// <param name="duplicateMode">同一映画が既に登録されている場合の処理モード。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <returns>作成されたタスク ID を格納した Result。</returns>
    Task<Result<Guid>> EnqueueJsonImportAsync(IEnumerable<MovieImportDto> movies, ImportTaskRequester requester, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken);

    /// <summary>
    /// 平文テキストからインポートタスクを作成してキューに追加する。
    /// テキストはカンマまたは改行で区切られた ID の一覧として扱う。
    /// 成功時は作成されたタスク ID を格納した Result を返す。失敗時は例外情報を含む Result を返す。
    /// </summary>
    /// <param name="text">カンマまたは改行で区切られた ID の一覧を含む平文テキスト。</param>
    /// <param name="provider">外部プロバイダー。</param>
    /// <param name="requester">確認済みのインポート依頼者。</param>
    /// <param name="duplicateMode">同一映画が既に登録されている場合の処理モード。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <param name="contentType">全件に適用する作品種別。未指定の場合は映画。</param>
    /// <returns>作成されたタスク ID を格納した Result。</returns>
    Task<Result<Guid>> EnqueuePlainTextImportAsync(string text, ExternalProvider provider, ImportTaskRequester requester, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken, ExternalContentType? contentType = null);

    /// <summary>
    /// 平文テキストから映画を一括登録する。
    /// テキストをカンマまたは改行で分割して ID を抽出し、各 ID に対して登録を実施する。
    /// 成功時はインポート結果を格納した Result を返す。失敗時は例外情報を含む Result を返す。
    /// </summary>
    /// <param name="text">カンマまたは改行で区切られた ID の一覧を含む平文テキスト。</param>
    /// <param name="provider">外部プロバイダー。</param>
    /// <param name="duplicateMode">同一映画が既に登録されている場合の処理モード。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <param name="contentType">全件に適用する作品種別。未指定の場合は映画。</param>
    /// <returns>成功件数・失敗件数・各アイテムの結果一覧を含むインポート結果を格納した Result。</returns>
    Task<Result<ImportResult>> ImportFromPlainTextAsync(string text, ExternalProvider provider, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken, ExternalContentType? contentType = null);

    /// <summary>
    /// CSV テキストから映画を一括登録する。
    /// 成功時はインポート結果を格納した Result を返す。失敗時は例外情報を含む Result を返す。
    /// </summary>
    /// <param name="csvText">CSV テキスト。</param>
    /// <param name="provider">外部プロバイダー。</param>
    /// <param name="duplicateMode">同一映画が既に登録されている場合の処理モード。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <param name="contentType">全件に適用する作品種別。未指定の CSV は各行の Type 列に従う。</param>
    /// <returns>成功件数・失敗件数・各行の結果一覧を含むインポート結果を格納した Result。</returns>
    Task<Result<ImportResult>> ImportFromCsvTextAsync(string csvText, ExternalProvider provider, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken, ExternalContentType? contentType = null);

    /// <summary>
    /// CSV ストリームから映画を一括登録する。
    /// 成功時はインポート結果を格納した Result を返す。失敗時は例外情報を含む Result を返す。
    /// </summary>
    /// <param name="stream">CSV ストリーム。</param>
    /// <param name="provider">外部プロバイダー。</param>
    /// <param name="duplicateMode">同一映画が既に登録されている場合の処理モード。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <param name="contentType">全件に適用する作品種別。未指定の CSV は各行の Type 列に従う。</param>
    /// <returns>成功件数・失敗件数・各行の結果一覧を含むインポート結果を格納した Result。</returns>
    Task<Result<ImportResult>> ImportFromCsvStreamAsync(Stream stream, ExternalProvider provider, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken, ExternalContentType? contentType = null);

    /// <summary>
    /// <see cref="MovieImportDto"/> の一覧から映画を一括登録する。
    /// 成功時はインポート結果を格納した Result を返す。失敗時は例外情報を含む Result を返す。
    /// </summary>
    /// <param name="movies">登録する映画データの一覧。</param>
    /// <param name="duplicateMode">同一映画が既に登録されている場合の処理モード。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <returns>成功件数・失敗件数・各映画の結果一覧を含むインポート結果を格納した Result。</returns>
    Task<Result<ImportResult>> ImportFromJsonAsync(IEnumerable<MovieImportDto> movies, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken);

    /// <summary>
    /// JSON ストリームから映画を一括登録する。
    /// 成功時はインポート結果を格納した Result を返す。失敗時は例外情報を含む Result を返す。
    /// </summary>
    /// <param name="stream">JSON ストリーム。</param>
    /// <param name="duplicateMode">同一映画が既に登録されている場合の処理モード。</param>
    /// <param name="cancellationToken">キャンセル トークン。</param>
    /// <returns>成功件数・失敗件数・各映画の結果一覧を含むインポート結果を格納した Result。</returns>
    Task<Result<ImportResult>> ImportFromJsonStreamAsync(Stream stream, DuplicateHandlingMode duplicateMode, CancellationToken cancellationToken);
}
