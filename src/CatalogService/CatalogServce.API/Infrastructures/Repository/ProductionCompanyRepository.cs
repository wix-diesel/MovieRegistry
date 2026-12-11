using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    public class ProductionCompanyRepository
    {
        private readonly ILogger<ProductionCompanyRepository> _logger;
        private readonly MovieDbContext _db;

        public ProductionCompanyRepository(ILogger<ProductionCompanyRepository> logger, MovieDbContext db)
        {
            _logger = logger;
            _db = db;
        }

        public async Task<List<ProductionCompany>> GetProductionCompaniesAsync()
        {
            return await _db.ProductionCompanies.ToListAsync();
        }

        public async Task<ProductionCompany> AddProductionCompanyAsync(ProductionCompany productionCompany)
        {
            // 同一名称の制作会社が既に登録されている場合は既存のものを返す
            var existing = await _db.ProductionCompanies
                .FirstOrDefaultAsync(p => p.Name == productionCompany.Name)
                .ConfigureAwait(false);
            if (existing != null)
            {
                return existing;
            }

            var added = await _db.ProductionCompanies.AddAsync(productionCompany);
            await _db.SaveChangesAsync();
            return added.Entity;
        }

        public async Task<ProductionCompany> UpdateProductionCompanyAsync(ProductionCompany productionCompany)
        {
            var existing = await _db.ProductionCompanies.FindAsync(productionCompany.Id);
            if (existing == null)
            {
                throw new KeyNotFoundException($"ProductionCompany with ID {productionCompany.Id} not found.");
            }
            existing.Name = productionCompany.Name;
            existing.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync();
            return existing;
        }

        public async Task DeleteProductionCompanyAsync(int id)
        {
            var productionCompany = await _db.ProductionCompanies.FindAsync(id);
            if (productionCompany == null)
            {
                throw new KeyNotFoundException($"ProductionCompany with ID {id} not found.");
            }
            _db.ProductionCompanies.Remove(productionCompany);
            await _db.SaveChangesAsync();
        }

        public async Task<List<ProductionCompany>> GetProductionCompaniesByIdsAsync(IEnumerable<int> ids)
        {
            if (ids == null) return new List<ProductionCompany>();

            var idList = ids.Distinct().ToList();
            if (idList.Count == 0) return new List<ProductionCompany>();

            return await _db.ProductionCompanies
                .Where(p => idList.Contains(p.Id))
                .ToListAsync()
                .ConfigureAwait(false);
        }

        /// <summary>
        /// 複数の制作会社を一括で追加します。
        /// 同一名称の制作会社が既に登録されている場合は既存のものを使用します。
        /// 入力リスト内の重複名称も除去されます。
        /// </summary>
        public Task<List<ProductionCompany>> AddProductionCompaniesAsync(IEnumerable<ProductionCompany> companies)
            => NamedEntityBulkAdd.ExecuteAsync(_db, _db.ProductionCompanies, companies);
    }
}
