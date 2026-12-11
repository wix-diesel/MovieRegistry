using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain.Entities;
using Riok.Mapperly.Abstractions;

namespace MovieRegistry.Catalog.API.Application.Mappers
{
    [Mapper]
    public partial class ProductionCompanyMapper
    {
        // Request DTO → Entity
        public partial ProductionCompany ToEntity(ProductionCompanyDTO request);

        // Entity → Response DTO
        public partial ProductionCompanyDTO ToDTO(ProductionCompany entity);
        public partial List<ProductionCompanyDTO> ToDTO(List<ProductionCompany> entities);
    }
}
