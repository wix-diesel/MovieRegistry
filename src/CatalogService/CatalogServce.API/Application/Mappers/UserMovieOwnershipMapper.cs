using MovieRegistry.Catalog.API.Domain.Entities;
using MovieCollector.Shared.DTOs;
using Riok.Mapperly.Abstractions;

namespace MovieRegistry.Catalog.API.Application.Mappers
{
    [Mapper]
    public partial class UserMovieOwnershipMapper
    {
        // 所有情報更新用 Request DTO（UpsertUserMovieOwnershipDto）→ Entity
        public partial UserMovieOwnership ToEntity(UpsertUserMovieOwnershipDto request);

        // Entity → Response DTO
        public partial UserMovieOwnershipDto ToDTO(UserMovieOwnership entity);
    }
}
