namespace MovieRegistry.Import.API.Application.DTOs;

/// <summary>放送予定ファイルと画面で指定した登録方針。</summary>
public sealed class BroadcastImportFileRequest
{
    /// <summary>UTF-8 の CSV または JSON。</summary>
    public required IFormFile File { get; init; }
    /// <summary>未登録映画も登録する。</summary>
    public bool RegisterMissingMovies { get; init; }
    /// <summary>TMDB 未掲載作品も登録する。</summary>
    public bool RegisterWithoutTmdb { get; init; }
}

/// <summary>入力位置と修正内容。JSON の行番号は配列内の通し番号。</summary>
public sealed record BroadcastInputError(int LineNumber, string Field, string Message);
