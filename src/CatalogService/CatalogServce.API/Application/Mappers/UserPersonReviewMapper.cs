using MovieRegistry.Catalog.API.Domain.Entities;
using MovieCollector.Shared.DTOs;
using Riok.Mapperly.Abstractions;

namespace MovieRegistry.Catalog.API.Application.Mappers
{
    [Mapper]
    public partial class UserPersonReviewMapper
    {
        // Entity → Response DTO
        public partial UserPersonReviewDto ToDTO(UserPersonReview entity);
    }
}
