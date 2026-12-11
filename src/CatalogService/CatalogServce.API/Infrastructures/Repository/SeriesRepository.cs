using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    /// <summary>
    /// シリーズに対する永続化操作を提供するリポジトリ実装。
    /// </summary>
    public class SeriesRepository :ISeriesRepository
    {
        private readonly ILogger<SeriesRepository> _logger;

        private readonly MovieDbContext _db;

        public SeriesRepository(ILogger<SeriesRepository> logger, MovieDbContext db)
        {
            _logger = logger;
            _db = db;
        }

        /// <summary>
        /// 全てのシリーズを取得します。
        /// 関連プロパティ（例: Movies）は Series エンティティに存在しないため、Include は使用しません。
        /// </summary>
        public async Task<List<Series>> GetSeriesAsync()
        {
            try
            {
                // 読み取り専用のため AsNoTracking を使用
                return await _db.Series
                    .AsNoTracking()
                    .ToListAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Series の一覧取得中にエラーが発生しました。");
                throw;
            }
        }

        /// <summary>
        /// 指定 ID のシリーズを取得します。存在しない場合は null を返します。
        /// </summary>
        public async Task<Series?> GetSeriesByIdAsync(int id)
        {
            try
            {
                return await _db.Series
                    .AsNoTracking()
                    .FirstOrDefaultAsync(s => s.Id == id)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Series(Id={SeriesId}) の取得中にエラーが発生しました。", id);
                throw;
            }
        }

        /// <summary>
        /// 指定された ID リストにマッチする Series エンティティの一覧を取得します。
        /// 存在しない ID は無視されます。
        /// </summary>
        /// <param name="ids">取得する Series の ID リスト</param>
        /// <returns>見つかった Series のリスト</returns>
        public async Task<List<Series>> GetSeriesByIdsAsync(IEnumerable<int> ids)
        {
            if (ids == null) return new List<Series>();

            var idList = ids.Distinct().ToList();
            if (idList.Count == 0) return new List<Series>();

            var series = await _db.Series
                .AsNoTracking()
                .Where(s => idList.Contains(s.Id))
                .ToListAsync()
                .ConfigureAwait(false);

            return series;
        }

        /// <summary>
        /// 新しいシリーズを追加します。追加後のエンティティを返します。
        /// </summary>
        public async Task<Series> AddSeriesAsync(Series series, IReadOnlyList<long>? movieIds = null)
        {
            try
            {
                if (movieIds is { Count: > 0 })
                {
                    var found = await _db.Movies.CountAsync(movie => movieIds.Contains(movie.Id))
                        .ConfigureAwait(false);
                    if (found != movieIds.Count)
                    {
                        throw new ArgumentException("収録作品に存在しない映画、または重複があります。");
                    }

                    _db.MovieSeries.AddRange(movieIds.Select((id, index) => new MovieSeries
                    {
                        Series = series,
                        MovieId = id,
                        DisplayOrder = index,
                    }));
                }

                var entry = _db.Series.Add(series);
                await _db.SaveChangesAsync().ConfigureAwait(false);
                return entry.Entity;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Series の追加中にエラーが発生しました。");
                throw;
            }
        }

        /// <summary>
        /// 現在の収録作品すべての並び順を一括で保存します。
        /// </summary>
        public async Task<bool> SetMovieOrderAsync(int seriesId, IReadOnlyList<long> movieIds)
        {
            if (!await _db.Series.AnyAsync(series => series.Id == seriesId).ConfigureAwait(false))
            {
                throw new KeyNotFoundException($"Series {seriesId} was not found.");
            }

            var memberships = await _db.MovieSeries.Where(item => item.SeriesId == seriesId)
                .ToDictionaryAsync(item => item.MovieId).ConfigureAwait(false);
            if (movieIds.Count != memberships.Count || !new HashSet<long>(movieIds).SetEquals(memberships.Keys))
            {
                return false;
            }

            for (var index = 0; index < movieIds.Count; index++)
            {
                var membership = memberships[movieIds[index]];
                membership.DisplayOrder = index;
                // 位置が同じ作品も更新し、同時に並べ替えた場合に異なる順番が混ざらないようにする。
                _db.Entry(membership).Property(item => item.DisplayOrder).IsModified = true;
            }

            try
            {
                await _db.SaveChangesAsync().ConfigureAwait(false);
                return true;
            }
            catch (DbUpdateConcurrencyException)
            {
                return false;
            }
        }

        /// <summary>
        /// 既存のシリーズを更新します。存在しない場合は KeyNotFoundException を投げます。
        /// </summary>
        public async Task<Series> UpdateSeriesAsync(Series series)
        {
            try
            {
                var existing = await _db.Series
                    .FirstOrDefaultAsync(s => s.Id == series.Id)
                    .ConfigureAwait(false);

                if (existing == null)
                {
                    throw new KeyNotFoundException($"Series with ID {series.Id} not found.");
                }

                // 必要なプロパティを更新（ここでは Name を更新）
                existing.Name = series.Name ?? string.Empty;
                existing.PosterPath = series.PosterPath;
                existing.BackdropPath = series.BackdropPath;
                existing.Description = series.Description;

                _db.Series.Update(existing);
                await _db.SaveChangesAsync().ConfigureAwait(false);
                return existing;
            }
            catch (KeyNotFoundException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Series(Id={SeriesId}) の更新中にエラーが発生しました。", series.Id);
                throw;
            }
        }

        /// <summary>
        /// 指定 ID のシリーズを削除します。存在しない場合は KeyNotFoundException を投げます。
        /// </summary>
        public async Task DeleteSeriesAsync(int id)
        {
            try
            {
                var existing = await _db.Series.FindAsync(new object[] { id }).ConfigureAwait(false);
                if (existing == null)
                {
                    throw new KeyNotFoundException($"Series with ID {id} not found.");
                }

                _db.Series.Remove(existing);
                await _db.SaveChangesAsync().ConfigureAwait(false);
            }
            catch (KeyNotFoundException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Series(Id={SeriesId}) の削除中にエラーが発生しました。", id);
                throw;
            }
        }
    }
}
