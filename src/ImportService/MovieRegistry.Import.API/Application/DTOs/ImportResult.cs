using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Import.API.Application.DTOs;

/// <summary>
/// 一括インポート処理の結果を表す。
/// </summary>
/// <param name="SuccessCount">成功件数。</param>
/// <param name="FailureCount">失敗件数。</param>
/// <param name="SkipCount">スキップ件数（既に登録済みのためスキップした件数）。</param>
/// <param name="Results">各アイテムの登録結果一覧。</param>
public sealed record ImportResult(
    int SuccessCount,
    int FailureCount,
    int SkipCount,
    IReadOnlyList<ImportItemResultDto> Results)
{
    /// <summary>放送予定の一括登録の場合の詳細。</summary>
    public BroadcastImportOutcome? Broadcast { get; init; }
}
