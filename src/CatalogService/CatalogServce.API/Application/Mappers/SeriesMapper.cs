using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain.Entities;
using Riok.Mapperly.Abstractions;

namespace MovieRegistry.Catalog.API.Application.Mappers
{
    [Mapper]
    public partial class SeriesMapper
    {
        // Request DTO → Entity
        [MapperIgnoreSource(nameof(SeriesDTO.MovieIds))]
        public partial Series ToEntity(SeriesDTO request);

        // Entity → Response DTO
        [MapperIgnoreTarget(nameof(SeriesDTO.MovieIds))]
        public partial SeriesDTO ToDTO(Series entity);
        public partial List<SeriesDTO> ToDTO(List<Series> entities);
    }
}
