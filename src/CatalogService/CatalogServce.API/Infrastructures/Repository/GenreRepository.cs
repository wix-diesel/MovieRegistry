using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    public class GenreRepository
    {
        private readonly ILogger<GenreRepository> _logger;

        private readonly MovieDbContext _db;

        public GenreRepository(ILogger<GenreRepository> logger, MovieDbContext db)
        {
            _logger = logger;
            _db = db;
        }

        public async Task<List<Genre>> GetGenresAsync()
        {
            var genres = await _db.Genres.ToListAsync();
            return genres;
        }

        /// <summary>
        /// ジャンルを取得します。query が指定された場合は名前で部分一致フィルタを DB クエリ内で行います。
        /// </summary>
        /// <param name="query">ジャンル名の検索文字列（省略時は全件取得）。</param>
        public async Task<List<Genre>> SearchGenresAsync(string? query = null)
        {
            var queryable = _db.Genres.AsQueryable();
            if (!string.IsNullOrWhiteSpace(query))
            {
                // EF.Functions.Like を使用して DB 側で大文字小文字を区別しない部分一致検索を実現する
                queryable = queryable.Where(g => g.Name != null && EF.Functions.Like(g.Name, $"%{query}%"));
            }
            return await queryable.ToListAsync().ConfigureAwait(false);
        }

        public async Task<Genre> AddGenreAsync(Genre genre)
        {
            var addedGenre = await _db.Genres.AddAsync(genre);
            await _db.SaveChangesAsync();
            return addedGenre.Entity;
        }

        public async Task<Genre> UpdateGenreAsync(Genre genre)
        {
            var registeredGenre = await _db.Genres.FindAsync(genre.Id);
            if (registeredGenre == null)
            {
                // GenreService は KeyNotFoundException を 404 として扱うため、種類を合わせる
                throw new KeyNotFoundException($"Genre with ID {genre.Id} not found.");
            }
            registeredGenre.Name  = genre.Name;
            registeredGenre.UpdatedAt = DateTime.UtcNow;

            await _db.SaveChangesAsync();
            return registeredGenre;
        }

        public async Task DeleteGenreAsync(int id)
        {
            var genre = await _db.Genres.FindAsync(id);
            if (genre == null)
            {
                // GenreService は KeyNotFoundException を 404 として扱うため、種類を合わせる
                throw new KeyNotFoundException($"Genre with ID {id} not found.");
            }
            _db.Genres.Remove(genre);
            await _db.SaveChangesAsync();
        }

        /// <summary>
        /// 指定された ID リストにマッチする Genre エンティティの一覧を取得します。
        /// 存在しない ID は無視されます。
        /// </summary>
        /// <param name="ids">取得する Genre の ID リスト</param>
        /// <returns>見つかった Genre のリスト</returns>
        public async Task<List<Genre>> GetGenresByIdsAsync(IEnumerable<int> ids)
        {
            if (ids == null) return new List<Genre>();

            var idList = ids.Distinct().ToList();
            if (idList.Count == 0) return new List<Genre>();

            var genres = await _db.Genres
                .Where(g => idList.Contains(g.Id))
                .ToListAsync()
                .ConfigureAwait(false);

            return genres;
        }

        /// <summary>
        /// 複数のジャンルを一括で追加します。
        /// 既に同名のジャンルが存在する場合は新規作成せず、既存のエンティティを返します。
        /// </summary>
        public Task<List<Genre>> AddGenresAsync(IEnumerable<Genre> genres)
            => NamedEntityBulkAdd.ExecuteAsync(_db, _db.Genres, genres);
    }
}
