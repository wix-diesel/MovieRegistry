using DotNext;
using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieRegistry.Catalog.API.Application.Services;

/// <summary>所有状態にかかわらず、本人の映画メモだけを操作する。</summary>
public sealed class UserMovieMemoService(MovieDbContext db)
{
    /// <summary>指定された本人のメモを取得する。未登録時は null を返す。</summary>
    public async Task<Result<string?>> GetAsync(Guid userId, long movieId, CancellationToken ct)
    {
        try
        {
            var memo = await db.UserMovieMemos.AsNoTracking()
                .Where(m => m.UserId == userId && m.MovieId == movieId)
                .Select(m => m.Memo).SingleOrDefaultAsync(ct);
            return Result.FromValue(memo);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result.FromException<string?>(ex);
        }
    }

    /// <summary>メモを保存する。対象映画が存在しない場合は false を返す。</summary>
    public async Task<Result<bool>> SaveAsync(Guid userId, long movieId, string memo, CancellationToken ct)
    {
        try
        {
            var current = await db.UserMovieMemos.FindAsync([userId, movieId], ct);
            if (current is null)
            {
                if (!await db.Movies.AnyAsync(m => m.Id == movieId, ct))
                    return Result.FromValue(false);
                db.UserMovieMemos.Add(new UserMovieMemo { UserId = userId, MovieId = movieId, Memo = memo });
            }
            else
            {
                current.Memo = memo;
            }
            await db.SaveChangesAsync(ct);
            return Result.FromValue(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result.FromException<bool>(ex);
        }
    }

    /// <summary>メモを削除する。未登録の場合も成功とする。</summary>
    public async Task<Result<bool>> DeleteAsync(Guid userId, long movieId, CancellationToken ct)
    {
        try
        {
            var current = await db.UserMovieMemos.FindAsync([userId, movieId], ct);
            if (current is not null)
            {
                db.UserMovieMemos.Remove(current);
                await db.SaveChangesAsync(ct);
            }
            return Result.FromValue(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Result.FromException<bool>(ex);
        }
    }
}
