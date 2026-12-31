using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using DotNext;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using MovieRegistry.Catalog.API.Application.Common;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieRegistry.Catalog.API.Application.Services;

/// <summary>放送予定のバッチ結果とカタログへの変更を同一トランザクションで確定する。</summary>
public sealed class BroadcastImportService(MovieDbContext db, TimeProvider time, ILogger<BroadcastImportService> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>通常の映画登録と同じトランザクションで、放送予定タスクに作成結果を記録する。</summary>
    internal async Task RecordMovieAsync(Guid taskId, MovieDetailDto movie, CancellationToken ct)
    {
        var tmdbId = movie.ExternalIds.SingleOrDefault(id => id.Provider == ExternalProvider.Tmdb)?.ExternalId;
        if (string.IsNullOrWhiteSpace(tmdbId))
            throw new ArgumentException("放送予定から登録する映画には TMDB ID が必要です。");

        var commit = await db.Set<BroadcastImportCommit>().FindAsync([taskId], ct);
        var pending = commit is null ? new BroadcastImportOutcome([], []) : ReadOutcome(commit);
        if (pending.Rows.Count > 0)
            throw new ConflictException("放送予定タスクは確定済みです。");

        var movieResult = new ImportItemResultDto
        {
            Title = movie.Title, MovieId = movie.Id, Status = RegisterStatus.Success, Source = "TMDB",
            Provider = ExternalProvider.Tmdb, ProviderId = tmdbId
        };
        if (commit is null)
        {
            commit = new BroadcastImportCommit { TaskId = taskId };
            db.Set<BroadcastImportCommit>().Add(commit);
        }
        commit.Outcome = JsonSerializer.Serialize(new BroadcastImportOutcome([], [.. pending.Movies, movieResult]), JsonOptions);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>映画 ID、TMDB ID、または作品名で既存映画を照合する。</summary>
    public async Task<Result<BroadcastMovieMatch>> LookupAsync(long? movieId, long? tmdbId, string? title, int? year, CancellationToken ct)
    {
        if (movieId is <= 0 || tmdbId is <= 0 || movieId.HasValue && tmdbId.HasValue ||
            title?.Length > 256 || year is < 1 or > 9999 || (!movieId.HasValue && !tmdbId.HasValue && string.IsNullOrWhiteSpace(title)))
            return Result.FromException<BroadcastMovieMatch>(new ArgumentException("映画の指定が不正です。"));

        try { return Result.FromValue(await FindMovieAsync(movieId, tmdbId, title, year, ct)); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "放送予定の映画照合に失敗しました。");
            return Result.FromException<BroadcastMovieMatch>(ex);
        }
    }

    /// <summary>タスクを一度だけ適用する。再実行では保存済みの結果を返す。</summary>
    public async Task<Result<BroadcastImportOutcome>> ApplyAsync(Guid taskId, List<BroadcastImportPlanRow> rows, CancellationToken ct)
    {
        if (rows is not { Count: > 0 and <= 500 } || rows.Any(row => row?.Input is null || row.Input.ValidateItem() is not null ||
            row.Movie is { } movie && (string.IsNullOrWhiteSpace(movie.Title) || movie.TmdbId.HasValue || row.Input.MovieId.HasValue)))
            return Result.FromException<BroadcastImportOutcome>(new ArgumentException("放送予定の登録候補が不正です。"));

        for (var attempt = 0; ; attempt++)
        {
            try { return Result.FromValue(await ApplyOnceAsync(taskId, rows, ct)); }
            catch (Exception ex) when (attempt < 2 && ex.GetBaseException() is SqlException { Number: 1205 })
            {
                db.ChangeTracker.Clear();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "放送予定の登録ジョブを確定できませんでした。タスク ID: {TaskId}", taskId);
                return Result.FromException<BroadcastImportOutcome>(ex);
            }
        }
    }

    private async Task<BroadcastImportOutcome> ApplyOnceAsync(Guid taskId, List<BroadcastImportPlanRow> rows, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var previous = await db.Set<BroadcastImportCommit>().FindAsync([taskId], ct);
        var previousOutcome = previous is null ? null : ReadOutcome(previous);
        if (previousOutcome?.Rows.Count > 0)
            return previousOutcome;

        var results = new List<BroadcastImportRowResult>(rows.Count);
        var movies = previousOutcome?.Movies.ToList() ?? [];
        var newMoviesById = movies.ToDictionary(movie => movie.MovieId!.Value);
        var reportedMovies = new HashSet<long>();
        var planned = new HashSet<(long MovieId, string Band, string Channel, DateTime Start)>();
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            var input = row.Input;
            var draft = row.Movie;
            var title = input.Title?.Trim();
            var tmdbId = input.TmdbId ?? draft?.TmdbId;
            var match = await FindMovieAsync(input.MovieId ?? row.Match?.MovieId, row.Match?.MovieId is null ? tmdbId : null,
                (title ?? draft?.Title), input.ProductionYear, ct);
            if (match.MovieId is null && !match.Ambiguous && draft is { TmdbId: null } && tmdbId.HasValue)
                match = await FindMovieAsync(null, null, draft.Title, draft.ProductionYear, ct);

            if (match.Ambiguous || match.MovieId is null && (draft is null || row.Failed))
            {
                var reason = match.Ambiguous ? "複数の映画に対応するため特定できません。" : row.Reason ?? "MovieRegistryに映画が見つかりません。";
                results.Add(new(index + 1, input, title, match.Ambiguous || row.Failed ? RegisterStatus.Failure : RegisterStatus.Skipped, reason));
                continue;
            }

            if (match.MovieId is null && draft is not null)
            {
                var movie = await AddMovieAsync(draft, ct);
                var movieResult = new ImportItemResultDto
                {
                    Title = movie.Title, MovieId = movie.Id, Status = RegisterStatus.Success, Source = "JSON",
                    Provider = ExternalProvider.Unknown
                };
                movies.Add(movieResult);
                newMoviesById.Add(movie.Id, movieResult);
                match = new(movie.Id, movie.Title);
            }

            var schedule = new MovieBroadcastSchedule { MovieId = match.MovieId!.Value };
            MovieBroadcastService.ApplyInput(schedule, input, time.GetUtcNow().UtcDateTime);
            var key = MovieBroadcastService.ImportKey(schedule);
            var existing = await db.MovieBroadcastSchedules.AsNoTracking()
                .Where(item => item.MovieId == key.MovieId && item.StartsAtUtc == key.Start).ToListAsync(ct);
            if (!planned.Add(key) || existing.Any(item => MovieBroadcastService.ImportKey(item) == key))
            {
                results.Add(new(index + 1, input, match.Title, RegisterStatus.Skipped, "放送予定が重複しています。"));
                continue;
            }

            db.MovieBroadcastSchedules.Add(schedule);
            var movieSource = newMoviesById.TryGetValue(schedule.MovieId, out var created) && reportedMovies.Add(schedule.MovieId)
                ? created.Source : null;
            results.Add(new(index + 1, input, match.Title, RegisterStatus.Success, null, movieSource));
        }

        var outcome = new BroadcastImportOutcome(results, movies);
        if (previous is null)
        {
            previous = new BroadcastImportCommit { TaskId = taskId };
            db.Set<BroadcastImportCommit>().Add(previous);
        }
        previous.Outcome = JsonSerializer.Serialize(outcome, JsonOptions);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return outcome;
    }

    internal async Task<BroadcastImportOutcome?> GetCommittedAsync(Guid taskId, CancellationToken ct)
    {
        var commit = await db.Set<BroadcastImportCommit>().AsNoTracking().SingleOrDefaultAsync(item => item.TaskId == taskId, ct);
        var outcome = commit is null ? null : ReadOutcome(commit);
        return outcome?.Rows.Count > 0 ? outcome : null;
    }

    private static BroadcastImportOutcome ReadOutcome(BroadcastImportCommit commit) =>
        JsonSerializer.Deserialize<BroadcastImportOutcome>(commit.Outcome, JsonOptions)!;

    private async Task<BroadcastMovieMatch> FindMovieAsync(long? movieId, long? tmdbId, string? title, int? year, CancellationToken ct)
    {
        var query = db.Movies.AsNoTracking();
        if (movieId.HasValue) query = query.Where(movie => movie.Id == movieId);
        else if (tmdbId.HasValue)
        {
            var key = tmdbId.Value.ToString(CultureInfo.InvariantCulture);
            query = query.Where(movie => movie.ExternalIds.Any(id => id.Provider == ExternalProvider.Tmdb && id.ExternalId == key));
        }
        else if (string.IsNullOrWhiteSpace(title)) return new(null, null);
        else
        {
            query = query.Where(movie => movie.Title == title || movie.OriginalTitle == title);
            if (year.HasValue)
                query = query.Where(movie => movie.BroadcastProductionYear == year || movie.ReleasedDate.Year == year);
        }

        var matches = await query.Select(movie => new BroadcastMovieMatch(movie.Id, movie.Title)).Take(2).ToListAsync(ct);
        return matches.Count switch { 1 => matches[0], 0 => new(null, null), _ => new(null, null, true) };
    }

    private async Task<Movie> AddMovieAsync(BroadcastMovieDraft draft, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var movie = new Movie
        {
            Title = draft.Title, OriginalTitle = draft.OriginalTitle, ReleasedDate = draft.ReleasedDate ?? default,
            Overview = draft.Overview, Runtime = draft.Runtime, BroadcastProductionYear = draft.ProductionYear,
            CreatedAt = now, UpdatedAt = now
        };
        db.Movies.Add(movie);
        await db.SaveChangesAsync(ct);
        return movie;
    }
}
