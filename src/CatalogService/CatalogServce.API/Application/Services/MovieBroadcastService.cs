using System.Globalization;
using DotNext;
using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieRegistry.Catalog.API.Application.Services;

/// <summary>放送予定の検証、保存、期間指定の取得を行います。</summary>
public class MovieBroadcastService : IMovieBroadcastService
{
    private readonly MovieDbContext _db;
    private readonly TimeProvider _time;
    private readonly ILogger<MovieBroadcastService> _logger;

    /// <summary>放送予定サービスを初期化します。</summary>
    public MovieBroadcastService(MovieDbContext db, TimeProvider time, ILogger<MovieBroadcastService> logger)
    {
        _db = db;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<Result<MovieBroadcastListDto>> GetUpcomingAsync(long movieId, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!await _db.Movies.AnyAsync(m => m.Id == movieId, cancellationToken))
                return Result.FromException<MovieBroadcastListDto>(new KeyNotFoundException("映画が見つかりません。"));
            var from = _time.GetUtcNow();
            var until = from.AddDays(30);
            var rows = await _db.MovieBroadcastSchedules.AsNoTracking()
                .Where(b => b.MovieId == movieId && b.EndsAtUtc > from.UtcDateTime && b.StartsAtUtc < until.UtcDateTime)
                .OrderBy(b => b.StartsAtUtc).ThenBy(b => b.Id).ToListAsync(cancellationToken);
            return Result.FromValue(new MovieBroadcastListDto { Items = rows.Select(ToDto).ToList(), From = from, Until = until });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "放送予定の取得に失敗しました。映画ID: {MovieId}", movieId);
            return Result.FromException<MovieBroadcastListDto>(ex);
        }
    }

    /// <inheritdoc />
    public Task<Result<MovieBroadcastDto>> CreateAsync(long movieId, MovieBroadcastWriteDto input, CancellationToken cancellationToken = default)
        => SaveAsync(movieId, null, input, cancellationToken);

    /// <inheritdoc />
    public Task<Result<MovieBroadcastDto>> UpdateAsync(long movieId, long id, MovieBroadcastWriteDto input, CancellationToken cancellationToken = default)
        => SaveAsync(movieId, id, input, cancellationToken);

    private async Task<Result<MovieBroadcastDto>> SaveAsync(long movieId, long? id, MovieBroadcastWriteDto input, CancellationToken cancellationToken)
    {
        var error = Validate(input);
        if (error is not null) return Result.FromException<MovieBroadcastDto>(error);
        try
        {
            if (!await _db.Movies.AnyAsync(m => m.Id == movieId, cancellationToken))
                return Result.FromException<MovieBroadcastDto>(new KeyNotFoundException("映画が見つかりません。"));
            var row = id.HasValue
                ? await _db.MovieBroadcastSchedules.SingleOrDefaultAsync(b => b.Id == id.Value && b.MovieId == movieId, cancellationToken)
                : new MovieBroadcastSchedule { MovieId = movieId };
            if (row is null) return Result.FromException<MovieBroadcastDto>(new KeyNotFoundException("放送予定が見つかりません。"));
            ApplyInput(row, input);
            if (!id.HasValue) _db.MovieBroadcastSchedules.Add(row);
            await _db.SaveChangesAsync(cancellationToken);
            return Result.FromValue(ToDto(row));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "放送予定の保存に失敗しました。映画ID: {MovieId}", movieId);
            return Result.FromException<MovieBroadcastDto>(ex);
        }
    }

    /// <inheritdoc />
    public async Task<Result<bool>> DeleteAsync(long movieId, long id, CancellationToken cancellationToken = default)
    {
        try
        {
            var row = await _db.MovieBroadcastSchedules.SingleOrDefaultAsync(b => b.MovieId == movieId && b.Id == id, cancellationToken);
            if (row is null) return Result.FromException<bool>(new KeyNotFoundException("放送予定が見つかりません。"));
            _db.MovieBroadcastSchedules.Remove(row);
            await _db.SaveChangesAsync(cancellationToken);
            return Result.FromValue(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "放送予定の削除に失敗しました。映画ID: {MovieId}", movieId);
            return Result.FromException<bool>(ex);
        }
    }

    /// <inheritdoc />
    public async Task<Result<List<MovieBroadcastDto>>> GetForManagementAsync(long movieId, CancellationToken cancellationToken = default)
    {
        try
        {
            if (!await _db.Movies.AnyAsync(m => m.Id == movieId, cancellationToken))
                return Result.FromException<List<MovieBroadcastDto>>(new KeyNotFoundException("映画が見つかりません。"));
            var rows = await _db.MovieBroadcastSchedules.AsNoTracking().Where(b => b.MovieId == movieId)
                .OrderBy(b => b.StartsAtUtc).ThenBy(b => b.Id).ToListAsync(cancellationToken);
            return Result.FromValue(rows.Select(ToDto).ToList());
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "管理用放送予定の取得に失敗しました。映画ID: {MovieId}", movieId);
            return Result.FromException<List<MovieBroadcastDto>>(ex);
        }
    }

    /// <inheritdoc />
    public async Task<Result<MovieBroadcastImportResultDto>> ImportAsync(MovieBroadcastImportDto input, CancellationToken cancellationToken = default)
    {
        if (input?.Items is not { Count: > 0 and <= 500 } items)
            return Result.FromException<MovieBroadcastImportResultDto>(new ArgumentException("放送予定は1〜500件で指定してください。"));
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var error = Validate(item);
            if (error is not null)
                return Result.FromException<MovieBroadcastImportResultDto>(new ArgumentException($"{i + 1}件目: {error.Message}"));
            if (item.MovieId.HasValue == item.TmdbId.HasValue || item.MovieId is <= 0 || item.TmdbId is <= 0)
                return Result.FromException<MovieBroadcastImportResultDto>(new ArgumentException($"{i + 1}件目: movieId または tmdbId のいずれか一方を正の整数で指定してください。"));
        }
        try
        {
            var resolved = await ResolveImportMovieIdsAsync(items, cancellationToken);
            if (!resolved.IsSuccessful)
                return Result.FromException<MovieBroadcastImportResultDto>(resolved.Error);

            var movieIds = resolved.Value.Distinct().ToList();
            var from = items.Min(i => i.StartsAt.UtcDateTime);
            var until = items.Max(i => i.StartsAt.UtcDateTime);
            var existing = await _db.MovieBroadcastSchedules.AsNoTracking()
                .Where(b => movieIds.Contains(b.MovieId) && b.StartsAtUtc >= from && b.StartsAtUtc <= until)
                .ToListAsync(cancellationToken);
            var keys = existing.Select(ImportKey).ToHashSet();
            var rows = new List<MovieBroadcastSchedule>();
            foreach (var (item, movieId) in items.Zip(resolved.Value))
            {
                var row = new MovieBroadcastSchedule { MovieId = movieId };
                ApplyInput(row, item);
                if (keys.Add(ImportKey(row))) rows.Add(row);
            }
            _db.MovieBroadcastSchedules.AddRange(rows);
            await _db.SaveChangesAsync(cancellationToken);
            return Result.FromValue(new MovieBroadcastImportResultDto { ImportedCount = rows.Count, SkippedCount = items.Count - rows.Count });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "放送予定の一括登録に失敗しました。");
            return Result.FromException<MovieBroadcastImportResultDto>(ex);
        }
    }

    private async Task<Result<long[]>> ResolveImportMovieIdsAsync(IReadOnlyList<MovieBroadcastImportItemDto> items, CancellationToken cancellationToken)
    {
        var registryIds = items.Select(i => i.MovieId).OfType<long>().Distinct().ToArray();
        var tmdbKeys = items.Select(i => i.TmdbId?.ToString(CultureInfo.InvariantCulture)).ToArray();
        var tmdbIds = tmdbKeys.OfType<string>().Distinct().ToArray();

        var foundRegistryIds = registryIds.Length == 0 ? [] :
            await _db.Movies.Where(m => registryIds.Contains(m.Id)).Select(m => m.Id).ToListAsync(cancellationToken);
        var tmdbMatches = tmdbIds.Length == 0 ? [] : await _db.ExternalIds
            .Where(e => e.MovieId.HasValue && e.Provider == ExternalProvider.Tmdb && tmdbIds.Contains(e.ExternalId))
            .Select(e => new { e.ExternalId, MovieId = e.MovieId!.Value }).Distinct().ToListAsync(cancellationToken);
        var tmdbMovieIds = tmdbMatches.ToLookup(e => e.ExternalId, e => e.MovieId);

        var missingRegistryIds = registryIds.Except(foundRegistryIds).ToArray();
        var missingTmdbIds = tmdbIds.Where(id => !tmdbMovieIds.Contains(id)).ToArray();
        var missing = new List<string>();
        if (missingRegistryIds.Length > 0) missing.Add($"映画ID {string.Join(", ", missingRegistryIds)}");
        if (missingTmdbIds.Length > 0) missing.Add($"TMDB映画ID {string.Join(", ", missingTmdbIds)}");
        if (missing.Count > 0)
            return Result.FromException<long[]>(new KeyNotFoundException($"{string.Join("、", missing)} が見つかりません。登録は行いませんでした。"));

        var ambiguousTmdbIds = tmdbMovieIds.Where(matches => matches.Count() > 1).Select(matches => matches.Key).ToArray();
        if (ambiguousTmdbIds.Length > 0)
            return Result.FromException<long[]>(new ArgumentException($"TMDB映画ID {string.Join(", ", ambiguousTmdbIds)} が複数の映画に対応しています。登録は行いませんでした。"));

        return Result.FromValue(items.Zip(tmdbKeys, (item, key) => item.MovieId ?? tmdbMovieIds[key!].Single()).ToArray());
    }

    private static (long MovieId, string Band, string Channel, DateTime Start) ImportKey(MovieBroadcastSchedule row)
        => (row.MovieId, row.Band.ToUpperInvariant(), row.ChannelName.ToUpperInvariant(), row.StartsAtUtc);

    private void ApplyInput(MovieBroadcastSchedule row, MovieBroadcastWriteDto input)
    {
        row.Band = input.Band.Trim().ToUpperInvariant();
        row.ChannelName = input.ChannelName.Trim();
        row.ChannelNumber = NullIfEmpty(input.ChannelNumber);
        row.StartsAtUtc = input.StartsAt.UtcDateTime;
        row.EndsAtUtc = input.EndsAt.UtcDateTime;
        row.Audio = input.Audio;
        row.IsFree = input.IsFree;
        row.Quality = NullIfEmpty(input.Quality);
        row.ProgramUrl = NullIfEmpty(input.ProgramUrl);
        row.UpdatedAtUtc = _time.GetUtcNow().UtcDateTime;
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ArgumentException? Validate(MovieBroadcastWriteDto? input)
    {
        if (input is null) return new ArgumentException("放送予定を指定してください。");
        if (input.Band?.Trim().ToUpperInvariant() is not ("BS" or "CS")) return new ArgumentException("放送種別はBSまたはCSを指定してください。");
        if (string.IsNullOrWhiteSpace(input.ChannelName) || input.ChannelName.Trim().Length > 100) return new ArgumentException("チャンネル名は1〜100文字で入力してください。");
        if (input.StartsAt == default) return new ArgumentException("開始日時を指定してください。");
        if (input.EndsAt == default) return new ArgumentException("終了日時を指定してください。");
        if (input.EndsAt <= input.StartsAt) return new ArgumentException("終了日時は開始日時より後にしてください。");
        if (input.Audio is not ("Unknown" or "Subtitled" or "Dubbed" or "Original")) return new ArgumentException("音声・字幕の種別が不正です。");
        if (input.ChannelNumber?.Trim().Length > 16 || input.Quality?.Trim().Length > 20) return new ArgumentException("チャンネル番号または画質の文字数が上限を超えています。");
        var url = NullIfEmpty(input.ProgramUrl);
        if (url is not null && (url.Length > 2048 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || !string.IsNullOrEmpty(uri.UserInfo)))
            return new ArgumentException("番組ページは認証情報を含まないHTTPまたはHTTPSのURLを入力してください。");
        return null;
    }

    private static MovieBroadcastDto ToDto(MovieBroadcastSchedule row) => new()
    {
        Id = row.Id, MovieId = row.MovieId, Band = row.Band, ChannelName = row.ChannelName, ChannelNumber = row.ChannelNumber,
        StartsAt = new DateTimeOffset(DateTime.SpecifyKind(row.StartsAtUtc, DateTimeKind.Utc)),
        EndsAt = new DateTimeOffset(DateTime.SpecifyKind(row.EndsAtUtc, DateTimeKind.Utc)),
        Audio = row.Audio, IsFree = row.IsFree, Quality = row.Quality, ProgramUrl = row.ProgramUrl,
        UpdatedAt = new DateTimeOffset(DateTime.SpecifyKind(row.UpdatedAtUtc, DateTimeKind.Utc)),
    };
}

