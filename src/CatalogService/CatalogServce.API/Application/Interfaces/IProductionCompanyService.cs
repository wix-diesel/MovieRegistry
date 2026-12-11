using System.Collections.Generic;
using System.Threading.Tasks;
using DotNext;
using MovieRegistry.Catalog.API.Application.DTOs;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    public interface IProductionCompanyService
    {
        Task<Result<List<ProductionCompanyDTO>>> GetProductionCompanyDTOsAsync();
        Task<Result<ProductionCompanyDTO>> AddProductionCompanyAsync(ProductionCompanyDTO dto);
        Task<Result<List<ProductionCompanyDTO>>> AddProductionCompaniesAsync(List<ProductionCompanyDTO> dtos);
        Task<Result<ProductionCompanyDTO>> UpdateProductionCompanyAsync(ProductionCompanyDTO dto);
        Task<Result<bool>> DeleteProductionCompanyAsync(int id);
    }
}
