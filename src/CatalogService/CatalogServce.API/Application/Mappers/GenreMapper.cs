using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain.Entities;
using Riok.Mapperly.Abstractions;

namespace MovieRegistry.Catalog.API.Application.Mappers
{
    [Mapper]
    public partial class GenreMapper
    {
        // Request DTO → Entity
        public partial Genre ToEntity(GenreDTO request);

        // Entity → Response DTO
        public partial GenreDTO ToDTO(Genre entity);
        public partial List<GenreDTO> ToDTO(List<Genre> entities);
    }
}
