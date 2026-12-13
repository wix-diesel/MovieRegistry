using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Import.API.Application.DTOs;

/// <summary>放送予定 JSON と未登録映画の取扱い。</summary>
/// <param name="Items">入力の放送予定。</param>
/// <param name="Source">履歴に表示するファイル名。</param>
/// <param name="RegisterMissingMovies">未登録映画も新規登録するかどうか。</param>
/// <param name="RegisterWithoutTmdb">TMDB 未掲載の場合に JSON から登録するかどうか。</param>
public sealed record BroadcastImportRequest(List<BroadcastImportItem> Items, string? Source = null,
    bool RegisterMissingMovies = false, bool RegisterWithoutTmdb = false);
