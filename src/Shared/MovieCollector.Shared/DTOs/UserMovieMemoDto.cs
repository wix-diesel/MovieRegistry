using System.ComponentModel.DataAnnotations;

namespace MovieCollector.Shared.DTOs;

/// <summary>本人の映画メモ。</summary>
/// <param name="UserId">利用者の内部識別子。</param>
/// <param name="MovieId">映画の識別子。</param>
/// <param name="Memo">メモ本文。</param>
public sealed record UserMovieMemoDto(Guid UserId, long MovieId, string Memo);

/// <summary>映画メモの保存要求。</summary>
/// <param name="Memo">空白以外を含む500文字以内の本文。</param>
public sealed record UpsertUserMovieMemoDto([Required, StringLength(500)] string Memo);
