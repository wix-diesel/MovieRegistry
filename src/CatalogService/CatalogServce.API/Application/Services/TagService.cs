using DotNext;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Mappers;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using MovieCollector.Shared.Enums;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// タグに関するビジネスロジックを提供するサービスクラス。
    /// リポジトリ呼び出しで発生した例外は <see cref="Result{T}"/> にラップして返します。
    /// </summary>
    public class TagService : ITagService
    {
        private const int MaxNameLength = 50;

        private readonly ILogger<TagService> _logger;

        private readonly TagRepository _tagRepo;

        private readonly TagMapper _tagMapper;

        public TagService(ILogger<TagService> logger, TagRepository tagRepo, TagMapper tagMapper)
        {
            _logger = logger;
            _tagRepo = tagRepo;
            _tagMapper = tagMapper;
        }

        /// <summary>
        /// 指定された種別のタグを全件取得します。
        /// 成功時は <see cref="Result{List{TagDTO}}"/> に TagDTO のリストを格納して返します。
        /// 失敗時は例外情報を含む Result を返します（例外はスローしません）。
        /// </summary>
        public async Task<Result<List<TagDTO>>> GetTagsAsync(TagKind kind)
        {
            try
            {
                var tags = await _tagRepo.GetTagsAsync(kind).ConfigureAwait(false);
                var result = _tagMapper.ToDTOList(tags);
                return Result.FromValue(result);
            }
            catch (Exception ex)
            {
                // 取得時の予期しないエラーはログに残し、Result にラップして返す
                _logger.LogError(ex, "An error occurred while retrieving tags.");
                return Result.FromException<List<TagDTO>>(ex);
            }
        }

        /// <summary>
        /// 指定した ID のタグを 1 件取得します。
        /// 存在しない場合は KeyNotFoundException を含む Result を返します（例外はスローしません）。
        /// </summary>
        /// <param name="id">取得対象のタグ ID。</param>
        public async Task<Result<TagDTO>> GetTagByIdAsync(long id)
        {
            try
            {
                var tag = await _tagRepo.GetTagByIdAsync(id).ConfigureAwait(false);
                return Result.FromValue(_tagMapper.ToDTO(tag));
            }
            catch (KeyNotFoundException ex)
            {
                // 対象が存在しないケースは 404 相当として呼び出し元で扱うため Result に例外を保持
                _logger.LogError(ex, "Tag with ID {TagId} not found.", id);
                return Result.FromException<TagDTO>(ex);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while retrieving Tag with ID {TagId}.", id);
                return Result.FromException<TagDTO>(ex);
            }
        }

        /// <summary>
        /// 新しいタグを指定された種別で追加します。
        /// 成功時は追加された TagDTO を格納した Result を返します。
        /// 失敗時は例外情報を含む Result を返します。
        /// </summary>
        public async Task<Result<TagDTO>> AddTagAsync(TagDTO tagDTO, TagKind kind)
        {
            var validationError = ValidateName(tagDTO?.Name);
            if (validationError is not null)
            {
                return Result.FromException<TagDTO>(validationError);
            }

            try
            {
                var tag = _tagMapper.ToEntity(tagDTO!);
                tag.Name = tagDTO!.Name.Trim();
                tag.Kind = kind;
                var addedTag = await _tagRepo.AddTagAsync(tag).ConfigureAwait(false);
                var result = _tagMapper.ToDTO(addedTag);
                return Result.FromValue(result);
            }
            catch (Exception ex)
            {
                // 追加時のエラーをログに残し、Result にラップして返す
                _logger.LogError(ex, "An error occurred while adding a tag.");
                return Result.FromException<TagDTO>(ex);
            }
        }

        /// <summary>
        /// 複数のタグを指定された種別で一括追加します。
        /// 成功時は追加された TagDTO のリストを格納した Result を返します。
        /// 失敗時は例外情報を含む Result を返します。
        /// </summary>
        public async Task<Result<List<TagDTO>>> AddTagsAsync(List<TagDTO> tagDTOs, TagKind kind)
        {
            if (tagDTOs is null || tagDTOs.Count == 0)
            {
                var ane = new ArgumentException("tagDTOs cannot be null or empty.", nameof(tagDTOs));
                _logger.LogError(ane, "AddTagsAsync called with null or empty tagDTOs.");
                return Result.FromException<List<TagDTO>>(ane);
            }

            try
            {
                var entities = tagDTOs.Select(dto =>
                {
                    var entity = _tagMapper.ToEntity(dto);
                    entity.Name = dto.Name?.Trim() ?? string.Empty;
                    entity.Kind = kind;
                    return entity;
                }).ToList();
                var added = await _tagRepo.AddTagsAsync(entities, kind).ConfigureAwait(false);
                return Result.FromValue(_tagMapper.ToDTOList(added));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "An error occurred while adding tags.");
                return Result.FromException<List<TagDTO>>(ex);
            }
        }

        /// <summary>
        /// 指定された TagDTO の内容で既存タグの名称を更新します。種別（Kind）は書き換えません。
        /// 存在しない場合は KeyNotFoundException を含む Result を返します。
        /// </summary>
        /// <param name="tagDTO">更新対象のタグ情報（Id を含むこと）。</param>
        /// <returns>更新後の TagDTO を含む Result もしくはエラー情報を含む Result。</returns>
        public async Task<Result<TagDTO>> UpdateTagAsync(TagDTO tagDTO)
        {
            var validationError = ValidateName(tagDTO?.Name);
            if (validationError is not null)
            {
                return Result.FromException<TagDTO>(validationError);
            }

            var tag = _tagMapper.ToEntity(tagDTO!);
            tag.Name = tagDTO!.Name.Trim();
            try
            {
                var updatedTag = await _tagRepo.UpdateTagAsync(tag).ConfigureAwait(false);
                var result = _tagMapper.ToDTO(updatedTag);
                return Result.FromValue(result);
            }
            catch (KeyNotFoundException ex)
            {
                // 対象が存在しないケースは 404 相当として呼び出し元で扱うため Result に例外を保持
                _logger.LogError(ex, "Tag with ID {TagId} not found for update.", tagDTO.Id);
                return Result.FromException<TagDTO>(ex);
            }
            catch (Exception ex)
            {
                // その他のエラーはログに残し、Result にラップして返す
                _logger.LogError(ex, "An error occurred while updating Tag with ID {TagId}.", tagDTO.Id);
                return Result.FromException<TagDTO>(ex);
            }
        }

        /// <summary>
        /// 指定した ID のタグを削除します。
        /// 成功時は true を格納した Result を返します。存在しない場合やエラー時は例外情報を含む Result を返します。
        /// </summary>
        /// <param name="id">削除対象のタグ ID。</param>
        public async Task<Result<bool>> DeleteTagAsync(long id)
        {
            try
            {
                await _tagRepo.DeleteTagAsync(id).ConfigureAwait(false);
                // 成功時は true を返す
                return Result.FromValue(true);
            }
            catch (KeyNotFoundException ex)
            {
                // 対象が存在しない場合は KeyNotFoundException をラップして返す
                _logger.LogError(ex, "Tag with ID {TagId} not found for deletion.", id);
                return Result.FromException<bool>(ex);
            }
            catch (Exception ex)
            {
                // その他のエラーはログに残し、Result にラップして返す
                _logger.LogError(ex, "An error occurred while deleting Tag with ID {TagId}.", id);
                return Result.FromException<bool>(ex);
            }
        }

        /// <summary>
        /// 名称を Trim し、空・空白のみ・Trim 後 50 文字超を検証します。
        /// 検証に失敗した場合は理由を含む例外を返します（成功時は null）。
        /// </summary>
        private static ArgumentException? ValidateName(string? name)
        {
            var trimmed = name?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(trimmed))
            {
                return new ArgumentException("タグ名は必須です。空白のみの名称は指定できません。", nameof(name));
            }
            if (trimmed.Length > MaxNameLength)
            {
                return new ArgumentException($"タグ名は{MaxNameLength}文字以内で指定してください。", nameof(name));
            }
            return null;
        }
    }
}
