using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieCollector.Shared.Enums;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    public class TagRepository
    {
        private readonly ILogger<TagRepository> _logger;

        private readonly MovieDbContext _db;

        public TagRepository(ILogger<TagRepository> logger, MovieDbContext db)
        {
            _logger = logger;
            _db = db;
        }

        /// <summary>
        /// 指定された種別のタグを名称順で全件取得します。
        /// 各タグには、種別に応じて MovieTags または PersonTags を集計した割り当て件数を設定します。
        /// </summary>
        /// <param name="kind">取得対象のタグ種別</param>
        public async Task<List<Tag>> GetTagsAsync(TagKind kind)
        {
            var query = kind == TagKind.Person
                ? _db.Tags
                    .Where(t => t.Kind == kind)
                    .GroupJoin(_db.PersonTags, t => t.Id, pt => pt.TagId, (t, pts) => new Tag
                    {
                        Id = t.Id,
                        Name = t.Name,
                        Kind = t.Kind,
                        CreatedAt = t.CreatedAt,
                        UpdatedAt = t.UpdatedAt,
                        AssignmentCount = pts.Count(),
                    })
                : _db.Tags
                    .Where(t => t.Kind == kind)
                    .GroupJoin(_db.MovieTags, t => t.Id, mt => mt.TagId, (t, mts) => new Tag
                    {
                        Id = t.Id,
                        Name = t.Name,
                        Kind = t.Kind,
                        CreatedAt = t.CreatedAt,
                        UpdatedAt = t.UpdatedAt,
                        AssignmentCount = mts.Count(),
                    });

            var tags = await query
                .OrderBy(t => t.Name)
                .ToListAsync()
                .ConfigureAwait(false);
            return tags;
        }

        /// <summary>
        /// 指定された ID のタグを 1 件取得します。存在しない場合は <see cref="KeyNotFoundException"/> を投げます。
        /// </summary>
        /// <param name="id">取得対象のタグ ID</param>
        public async Task<Tag> GetTagByIdAsync(long id)
        {
            var tag = await _db.Tags
                .AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == id)
                .ConfigureAwait(false);

            if (tag == null)
            {
                throw new KeyNotFoundException("Tag not found");
            }

            return tag;
        }

        /// <summary>
        /// 指定された ID リストにマッチする Tag エンティティの一覧を取得します。
        /// 存在しない ID は無視されます。
        /// </summary>
        /// <param name="ids">取得する Tag の ID リスト</param>
        /// <returns>見つかった Tag のリスト</returns>
        public async Task<List<Tag>> GetTagsByIdsAsync(IEnumerable<long> ids)
        {
            if (ids == null) return new List<Tag>();

            var idList = ids.Distinct().ToList();
            if (idList.Count == 0) return new List<Tag>();

            var tags = await _db.Tags
                .Where(t => idList.Contains(t.Id))
                .ToListAsync()
                .ConfigureAwait(false);

            return tags;
        }

        /// <summary>
        /// 新しい Tag を追加します。同一 Kind 内・大文字小文字非区別で重複する名称は拒否します。
        /// </summary>
        public async Task<Tag> AddTagAsync(Tag tag)
        {
            await ValidateTagDoesNotExistAsync(tag.Kind, tag.Name).ConfigureAwait(false);
            var addedTags = await _db.Tags.AddAsync(tag);
            await _db.SaveChangesAsync();
            return addedTags.Entity;
        }

        /// <summary>
        /// 指定された Tag の名称を更新します。種別（Kind）は書き換えません。
        /// 重複判定は自分自身を除外し、同一 Kind 内・大文字小文字非区別で行います。
        /// </summary>
        public async Task<Tag> UpdateTagAsync(Tag tag)
        {
            var registeredTag = await _db.Tags.FindAsync(tag.Id);
            if (registeredTag == null)
            {
                throw new KeyNotFoundException("Tag not found");
            }

            await ValidateTagDoesNotExistAsync(registeredTag.Kind, tag.Name, excludeId: tag.Id).ConfigureAwait(false);

            registeredTag.Name = tag.Name;
            registeredTag.UpdatedAt = DateTime.UtcNow;

            await _db.SaveChangesAsync();
            return registeredTag;
        }

        public async Task DeleteTagAsync(long id)
        {
            var tag = await _db.Tags.FindAsync(id);
            if (tag == null)
            {
                throw new KeyNotFoundException("Tag not found");
            }
            _db.Tags.Remove(tag);
            await _db.SaveChangesAsync();
        }

        #region
        /// <summary>
        /// 同一 Kind 内に大文字小文字非区別で同名の Tag が存在しないことを検証します。
        /// 存在する場合は <see cref="InvalidOperationException"/> を投げます。
        /// </summary>
        /// <param name="kind">検証対象の種別</param>
        /// <param name="tagName">検証対象の名称</param>
        /// <param name="excludeId">重複判定から除外する Tag の ID（更新時に自分自身を除外するため）</param>
        private async Task ValidateTagDoesNotExistAsync(TagKind kind, string tagName, long? excludeId = null)
        {
            var normalizedName = tagName.ToLower();
            var existingTag = await _db.Tags
                .AnyAsync(t => t.Kind == kind && t.Name.ToLower() == normalizedName && (!excludeId.HasValue || t.Id != excludeId.Value))
                .ConfigureAwait(false);
            if (existingTag)
            {
                throw new InvalidOperationException("Tag with the same name already exists");
            }
        }
        #endregion

        /// <summary>
        /// 複数のタグを指定した種別で一括追加します。
        /// 同一種別に同一名称のタグが既に登録されている場合は既存のものを使用します。
        /// </summary>
        public Task<List<Tag>> AddTagsAsync(IEnumerable<Tag> tags, TagKind kind)
        {
            var scopedTags = tags.Select(t => { t.Kind = kind; return t; });
            return NamedEntityBulkAdd.ExecuteAsync(_db, _db.Tags, scopedTags, t => t.Kind == kind);
        }
    }
}
