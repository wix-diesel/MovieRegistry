using System.Collections.Generic;
using System.Threading.Tasks;
using DotNext;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieCollector.Shared.Enums;

namespace MovieRegistry.Catalog.API.Application.Interfaces
{
    public interface ITagService
    {
        Task<Result<List<TagDTO>>> GetTagsAsync(TagKind kind);
        Task<Result<TagDTO>> GetTagByIdAsync(long id);
        Task<Result<TagDTO>> AddTagAsync(TagDTO tagDTO, TagKind kind);
        Task<Result<List<TagDTO>>> AddTagsAsync(List<TagDTO> tagDTOs, TagKind kind);
        Task<Result<TagDTO>> UpdateTagAsync(TagDTO tagDTO);
        Task<Result<bool>> DeleteTagAsync(long id);
    }
}
