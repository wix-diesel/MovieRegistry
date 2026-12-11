using MovieCollector.Shared.Enums;

namespace MovieRegistry.Import.API.Infrastructures.Repository;

/// <summary>作成日時とタスク ID で、前のページの末尾を指定します。</summary>
/// <param name="CreatedAt">前のページの末尾にあるタスクの作成日時。</param>
/// <param name="TaskId">前のページの末尾にあるタスクの ID。</param>
public readonly record struct ImportTaskScanCursor(DateTime CreatedAt, Guid TaskId)
{
    internal const int PageSize = 100;
}

/// <summary>復旧時にキューへ再投入する候補の識別情報と状態です。</summary>
/// <param name="TaskId">候補のタスク ID。</param>
/// <param name="Status">探索時の状態。</param>
/// <param name="CreatedAt">候補の作成日時。</param>
public sealed record ImportTaskRecoveryCandidate(Guid TaskId, ImportTaskStatus Status, DateTime CreatedAt);
