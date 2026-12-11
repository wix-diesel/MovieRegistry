using DotNext;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// 映画制作会社に関するビジネスロジックを提供するサービスクラス。
    /// </summary>
    public class ProductionCompanyService : IProductionCompanyService
    {
        private readonly ILogger<ProductionCompanyService> _logger;
        private readonly ProductionCompanyRepository _repository;
        private readonly ProductionCompanyMapper _mapper;

        public ProductionCompanyService(ILogger<ProductionCompanyService> logger, ProductionCompanyRepository repository, ProductionCompanyMapper mapper)
        {
            _logger = logger;
            _repository = repository;
            _mapper = mapper;
        }

        public async Task<Result<List<ProductionCompanyDTO>>> GetProductionCompanyDTOsAsync()
        {
            try
            {
                var companies = await _repository.GetProductionCompaniesAsync().ConfigureAwait(false);
                return Result.FromValue(_mapper.ToDTO(companies));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving production companies.");
                return Result.FromException<List<ProductionCompanyDTO>>(ex);
            }
        }

        public async Task<Result<ProductionCompanyDTO>> AddProductionCompanyAsync(ProductionCompanyDTO dto)
        {
            try
            {
                var entity = _mapper.ToEntity(dto);
                var added = await _repository.AddProductionCompanyAsync(entity).ConfigureAwait(false);
                return Result.FromValue(_mapper.ToDTO(added));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while adding a production company.");
                return Result.FromException<ProductionCompanyDTO>(ex);
            }
        }

        /// <summary>
        /// 複数の制作会社を一括で追加します。
        /// 成功時は追加された ProductionCompanyDTO のリストを格納した Result を返します。
        /// 失敗時は例外情報を含む Result を返します。
        /// </summary>
        public async Task<Result<List<ProductionCompanyDTO>>> AddProductionCompaniesAsync(List<ProductionCompanyDTO> dtos)
        {
            if (dtos is null || dtos.Count == 0)
            {
                var ane = new ArgumentException("dtos cannot be null or empty.", nameof(dtos));
                _logger.LogError(ane, "AddProductionCompaniesAsync called with null or empty dtos.");
                return Result.FromException<List<ProductionCompanyDTO>>(ane);
            }

            try
            {
                var entities = dtos.Select(dto => _mapper.ToEntity(dto)).ToList();
                var added = await _repository.AddProductionCompaniesAsync(entities).ConfigureAwait(false);
                return Result.FromValue(_mapper.ToDTO(added));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while adding production companies.");
                return Result.FromException<List<ProductionCompanyDTO>>(ex);
            }
        }

        public async Task<Result<ProductionCompanyDTO>> UpdateProductionCompanyAsync(ProductionCompanyDTO dto)
        {
            try
            {
                var entity = _mapper.ToEntity(dto);
                var updated = await _repository.UpdateProductionCompanyAsync(entity).ConfigureAwait(false);
                return Result.FromValue(_mapper.ToDTO(updated));
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogError(ex, "ProductionCompany with ID {Id} not found for update.", dto.Id);
                return Result.FromException<ProductionCompanyDTO>(ex);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while updating ProductionCompany with ID {Id}.", dto.Id);
                return Result.FromException<ProductionCompanyDTO>(ex);
            }
        }

        public async Task<Result<bool>> DeleteProductionCompanyAsync(int id)
        {
            try
            {
                await _repository.DeleteProductionCompanyAsync(id).ConfigureAwait(false);
                return Result.FromValue(true);
            }
            catch (KeyNotFoundException ex)
            {
                _logger.LogError(ex, "ProductionCompany with ID {Id} not found for deletion.", id);
                return Result.FromException<bool>(ex);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while deleting ProductionCompany with ID {Id}.", id);
                return Result.FromException<bool>(ex);
            }
        }
    }
}
