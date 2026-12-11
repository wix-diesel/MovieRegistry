using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain.Entities;
using Riok.Mapperly.Abstractions;

namespace MovieRegistry.Catalog.API.Application.Mappers
{
    [Mapper]
    public partial class TagMapper
    {
        // Request DTO → Entity
        public partial Tag ToEntity(TagDTO tagDTO);

        // Entity → Response DTO
        public partial TagDTO ToDTO(Tag entity);
        public partial List<TagDTO> ToDTOList(List<Tag> entities);
    }
}
