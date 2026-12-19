using MovieRegistry.Catalog.API.Domain.Entities;
using MovieCollector.Shared.DTOs;
using Riok.Mapperly.Abstractions;

namespace MovieRegistry.Catalog.API.Application.Mappers
{
    [Mapper]
    public partial class UserMovieOwnershipMapper
    {
        // Entity → Response DTO
        public partial UserMovieOwnershipDto ToDTO(UserMovieOwnership entity);
    }
}
