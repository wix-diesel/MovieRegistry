using System.Globalization;
using System.Text.RegularExpressions;
using DotNext;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Catalog.API.Application.Services;

public partial class UserMovieOwnershipService
{
    /// <summary>登録済みの映画を検索し、所有登録の可否を返します。</summary>
    public async Task<Result<List<OwnershipImportResultDto>>> PreviewImportAsync(Guid userId, IReadOnlyList<OwnershipImportItemDto> items)
    {
        try
        {
            return Result.FromValue(await ResolveImportAsync(userId, items).ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "所有映画の一括登録内容の確認に失敗しました。UserId={UserId}", userId);
            return Result.FromException<List<OwnershipImportResultDto>>(ex);
        }
    }

    /// <summary>確定時に ID と所有状態を再確認し、既存情報を更新せずに追加します。</summary>
    public async Task<Result<List<OwnershipImportResultDto>>> AddImportAsync(Guid userId, IReadOnlyList<OwnershipImportItemDto> items)
    {
        try
        {
            var results = await ResolveImportAsync(userId, items).ConfigureAwait(false);
            var ready = results.Where(r => r.Status == "Ready").ToList();
            if (ready.Count == 0) return Result.FromValue(results);

            var (added, notFound) = await _repository.BulkAddIfMissingAsync(userId,
                ready.Select(r => long.Parse(r.MovieId!, CultureInfo.InvariantCulture))).ConfigureAwait(false);
            foreach (var row in ready)
            {
                var movieId = long.Parse(row.MovieId!, CultureInfo.InvariantCulture);
                row.Status = notFound.Contains(movieId) ? "NotFound" : added.Contains(movieId) ? "Added" : "AlreadyOwned";
                row.Message = row.Status switch
                {
                    "Added" => "所有映画に登録しました。",
                    "NotFound" => "映画情報が未登録、または削除されています。",
                    _ => "所有登録済みです。既存の情報を保持しました。",
                };
            }
            return Result.FromValue(results);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "所有映画の一括登録に失敗しました。UserId={UserId}", userId);
            return Result.FromException<List<OwnershipImportResultDto>>(ex);
        }
    }

    private async Task<List<OwnershipImportResultDto>> ResolveImportAsync(Guid userId, IReadOnlyList<OwnershipImportItemDto> items)
    {
        var normalized = items.Select(NormalizeImportId).ToList();
        var ids = normalized.Where(n => n.HasValue).Select(n => n!.Value).Distinct().ToList();
        var movies = ids.Count == 0 ? [] : await _movieRepository.GetOwnershipImportCandidatesAsync(
            ids.Where(n => n.Source == "Registry").Select(n => long.Parse(n.Id, CultureInfo.InvariantCulture)).ToArray(),
            ids.Where(n => n.Source == "Tmdb").Select(n => n.Id).ToArray(),
            ids.Where(n => n.Source == "Imdb").Select(n => n.Id).ToArray()).ConfigureAwait(false);

        var lookup = movies.SelectMany(movie => movie.ExternalIds.Select(e =>
                (Key: (Source: e.Provider.ToString(), Id: e.ExternalId), Movie: movie))
            .Append((Key: (Source: "Registry", Id: movie.Id.ToString(CultureInfo.InvariantCulture)), Movie: movie)))
            .GroupBy(x => x.Key)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Movie).DistinctBy(m => m.Id).ToList());
        var owned = await _repository.GetOwnedMovieIdsAsync(userId, movies.Select(m => m.Id)).ConfigureAwait(false);
        var firstInputs = new Dictionary<long, int>();
        var results = new List<OwnershipImportResultDto>();

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var row = new OwnershipImportResultDto { InputIndex = item.InputIndex, Source = item.Source, Id = item.Id };
            results.Add(row);
            if (normalized[i] is not { } key)
            {
                row.Status = "Invalid";
                row.Message = "ID の種類または形式が不正です。";
                continue;
            }
            if (!lookup.TryGetValue(key, out var candidates))
            {
                row.Status = "NotFound";
                row.Message = "Movie Registry に映画情報が登録されていません。";
                continue;
            }
            if (candidates.Count != 1)
            {
                row.Status = "Ambiguous";
                row.Message = "外部 ID が複数の映画に対応しています。映画情報を確認してください。";
                continue;
            }

            var movie = candidates[0];
            row.MovieId = movie.Id.ToString(CultureInfo.InvariantCulture);
            row.Title = movie.Title;
            row.ReleaseYear = movie.ReleasedDate == default ? null : movie.ReleasedDate.Year;
            if (firstInputs.TryGetValue(movie.Id, out var firstIndex))
            {
                row.Status = "Duplicate";
                row.DuplicateOf = firstIndex;
                row.Message = $"入力 {firstIndex + 1} と同じ映画です。";
            }
            else
            {
                firstInputs.Add(movie.Id, item.InputIndex);
                row.Status = owned.Contains(movie.Id) ? "AlreadyOwned" : "Ready";
                row.Message = row.Status == "Ready" ? "登録可能です。" : "所有登録済みです。既存の情報を保持します。";
            }
        }
        return results;
    }

    private static (string Source, string Id)? NormalizeImportId(OwnershipImportItemDto item)
    {
        var id = item.Id?.Trim() ?? string.Empty;
        if (id.Length is 0 or > 64) return null;
        var source = item.Source?.Trim().ToLowerInvariant();
        if (source == "imdb")
            return Regex.IsMatch(id, @"\Att[0-9]{7,18}\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
                ? ("Imdb", id.ToLowerInvariant()) : null;
        if (source is not ("registry" or "tmdb")) return null;
        return long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var numericId) && numericId > 0
            ? (source == "registry" ? "Registry" : "Tmdb", numericId.ToString(CultureInfo.InvariantCulture)) : null;
    }
}
