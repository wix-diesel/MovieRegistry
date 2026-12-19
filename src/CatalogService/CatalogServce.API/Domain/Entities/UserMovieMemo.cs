namespace MovieRegistry.Catalog.API.Domain.Entities;

/// <summary>映画の所有状態とは独立した本人用のメモ。</summary>
public sealed class UserMovieMemo
{
    /// <summary>個人データの保存先を表す識別子。</summary>
    public Guid UserId { get; set; }

    /// <summary>映画の識別子。</summary>
    public long MovieId { get; set; }

    /// <summary>メモ本文。</summary>
    public required string Memo { get; set; }
}
