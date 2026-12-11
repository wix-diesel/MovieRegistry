using MovieCollector.Shared.DTOs;
using MovieRegister.MovieRegisterApi;
using MovieRegister.MovieRegisterApi.Dto;

namespace MovieRegister.Services;

/// <summary>
/// JSON インポート 1 回分のマスタ名を ID に解決する。同じインポート内の作品で順番に使用する。
/// </summary>
public sealed class MovieImportMasterResolver
{
    private readonly MasterIds<int> _genres = new();
    private readonly MasterIds<long> _tags = new();
    private readonly MasterIds<int> _companies = new();
    private Dictionary<string, int>? _series;

    internal async Task<(List<int> GenreIds, List<long> TagIds, List<int> SeriesIds, List<int> ProductionCompanyIds)> ResolveAsync(
        IMovieRegisterApiClient apiClient, MovieImportDto movie, CancellationToken cancellationToken)
    {
        var genres = await _genres.ResolveBulkAsync(movie.Genres, apiClient.GetGenresAsync, apiClient.CreateGenresAsync,
            genre => (genre.Name, genre.Id), cancellationToken);
        var tags = await _tags.ResolveBulkAsync(movie.Tags, apiClient.GetTagsAsync, apiClient.CreateTagsAsync,
            tag => (tag.Name, tag.Id), cancellationToken);
        var series = await ResolveSeriesAsync(apiClient, movie.Series, cancellationToken);
        var companies = await _companies.ResolveBulkAsync(movie.ProductionCompanies,
            apiClient.GetProductionCompaniesAsync, apiClient.CreateProductionCompaniesAsync,
            company => (company.Name, company.Id), cancellationToken);

        return (genres, tags, series, companies);
    }

    private async Task<List<int>> ResolveSeriesAsync(
        IMovieRegisterApiClient apiClient, IEnumerable<string>? input, CancellationToken cancellationToken)
    {
        var names = GetNames(input);
        if (names.Count == 0)
        {
            return [];
        }

        // シリーズの作成 API は既存 ID を返さないため、未解決の名前は作成前に最新の一覧で確認する。
        if (_series is not { } lookup || names.Any(name => !lookup.ContainsKey(name)))
        {
            var existing = await apiClient.GetSeriesAsync(cancellationToken);
            lookup = existing.ToDictionary(series => series.Name, series => series.Id, StringComparer.OrdinalIgnoreCase);
            _series = lookup;
        }

        var result = new List<int>(names.Count);
        foreach (var name in names)
        {
            if (!lookup.TryGetValue(name, out var id))
            {
                var created = await apiClient.CreateSeriesAsync(new SeriesDto { Name = name }, cancellationToken);
                lookup[created.Name] = id = created.Id;
            }

            result.Add(id);
        }

        return result;
    }

    private static List<string> GetNames(IEnumerable<string>? input) =>
        input?.Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList() ?? [];

    private sealed class MasterIds<TId>
    {
        private Dictionary<string, TId>? _ids;

        internal async Task<List<TId>> ResolveBulkAsync<TDto>(
            IEnumerable<string>? input,
            Func<CancellationToken, Task<IReadOnlyList<TDto>>> get,
            Func<IEnumerable<string>, CancellationToken, Task<IReadOnlyList<TDto>>> create,
            Func<TDto, (string Name, TId Id)> project,
            CancellationToken cancellationToken)
        {
            var names = GetNames(input);
            if (names.Count == 0)
            {
                return [];
            }

            var lookup = _ids ??= (await get(cancellationToken))
                .Select(project)
                .ToDictionary(item => item.Name, item => item.Id, StringComparer.OrdinalIgnoreCase);
            var result = new List<TId>(names.Count);
            var toCreate = new List<string>();
            foreach (var name in names)
            {
                if (lookup.TryGetValue(name, out var id))
                {
                    result.Add(id);
                }
                else
                {
                    toCreate.Add(name);
                }
            }

            if (toCreate.Count > 0)
            {
                // 作成に失敗した場合は、並行登録の結果も含めて次の作品で一覧を取り直す。
                _ids = null;
                var created = await create(toCreate, cancellationToken);
                foreach (var (name, id) in created.Select(project))
                {
                    lookup[name] = id;
                    result.Add(id);
                }

                _ids = lookup;
            }

            return result;
        }
    }
}
