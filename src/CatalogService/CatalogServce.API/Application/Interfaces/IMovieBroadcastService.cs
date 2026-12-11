using DotNext;
using MovieRegistry.Catalog.API.Application.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces;

/// <summary>映画の放送予定を管理します。</summary>
public interface IMovieBroadcastService
{
    /// <summary>放送中および今後30日間の予定を取得します。</summary>
    Task<Result<MovieBroadcastListDto>> GetUpcomingAsync(long movieId, CancellationToken cancellationToken = default);
    /// <summary>管理用に期間制限なしの放送予定を取得します。</summary>
    Task<Result<List<MovieBroadcastDto>>> GetForManagementAsync(long movieId, CancellationToken cancellationToken = default);
    /// <summary>全入力を検証し、重複を除いて放送予定を一括登録します。</summary>
    Task<Result<MovieBroadcastImportResultDto>> ImportAsync(MovieBroadcastImportDto input, CancellationToken cancellationToken = default);
    /// <summary>放送予定を新規登録します。</summary>
    Task<Result<MovieBroadcastDto>> CreateAsync(long movieId, MovieBroadcastWriteDto input, CancellationToken cancellationToken = default);
    /// <summary>指定した映画の放送予定を更新します。</summary>
    Task<Result<MovieBroadcastDto>> UpdateAsync(long movieId, long id, MovieBroadcastWriteDto input, CancellationToken cancellationToken = default);
    /// <summary>指定した映画の放送予定を削除します。</summary>
    Task<Result<bool>> DeleteAsync(long movieId, long id, CancellationToken cancellationToken = default);
}

