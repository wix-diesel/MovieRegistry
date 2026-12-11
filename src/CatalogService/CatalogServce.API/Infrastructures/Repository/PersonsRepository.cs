using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;
using static System.Net.Mime.MediaTypeNames;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository
{
    public class PersonsRepository : IPersonsRepository
    {
        private readonly ILogger<PersonsRepository> _logger;

        private readonly MovieDbContext _db;

        public PersonsRepository(ILogger<PersonsRepository> logger, MovieDbContext db)
        {
            _logger = logger;
            _db = db;
        }

        public async Task<List<Person>> GetPersonsAsync(int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, Guid? userId = null, long? tagId = null)
        {
            var query = _db.Persons
                .Include(p => p.Images).Include(p => p.ExternalIds)
                .AsQueryable();

            query = ApplyTagFilter(query, tagId);
            query = ApplyPersonSort(query, sortBy, sortOrder, userId);

            var persons = await query
                .Skip(skip)
                .Take(take)
                .ToListAsync().ConfigureAwait(false);
            return persons;
        }

        public async Task<int> GetPersonCountAsync(long? tagId = null)
        {
            return await ApplyTagFilter(_db.Persons.AsQueryable(), tagId)
                .CountAsync().ConfigureAwait(false);
        }

        public async Task<int> GetSearchPersonCountAsync(string query, long? tagId = null)
        {
            var normalizedQuery = query.Trim().ToLowerInvariant();
            var countQuery = _db.Persons
                .Where(p => p.Name.ToLower().Contains(normalizedQuery)
                    || (p.EnglishName != null && p.EnglishName.ToLower().Contains(normalizedQuery)));

            return await ApplyTagFilter(countQuery, tagId)
                .CountAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// Person のクエリにタグ絞り込みを適用します。tagId が null の場合は元のクエリをそのまま返します。
        /// </summary>
        private static IQueryable<Person> ApplyTagFilter(IQueryable<Person> query, long? tagId)
        {
            if (!tagId.HasValue)
            {
                return query;
            }

            return query.Where(p => p.Tags.Any(t => t.Id == tagId.Value));
        }

        /// <summary>
        /// 名前で Person を検索します。Name または EnglishName に検索文字列が含まれる Person を返します。
        /// </summary>
        /// <param name="query">検索文字列</param>
        /// <param name="skip">スキップ件数。既定値 0。</param>
        /// <param name="take">取得最大件数。既定値 50。</param>
        public async Task<List<Person>> SearchPersonsByNameAsync(string query, int skip = 0, int take = 50, string? sortBy = null, string? sortOrder = null, Guid? userId = null, long? tagId = null)
        {
            var normalizedQuery = query.Trim().ToLowerInvariant();
            var dataQuery = _db.Persons
                .Include(p => p.Images).Include(p => p.ExternalIds)
                .Where(p => p.Name.ToLower().Contains(normalizedQuery)
                    || (p.EnglishName != null && p.EnglishName.ToLower().Contains(normalizedQuery)))
                .AsQueryable();

            dataQuery = ApplyTagFilter(dataQuery, tagId);
            dataQuery = ApplyPersonSort(dataQuery, sortBy, sortOrder, userId);

            var persons = await dataQuery
                .Skip(skip)
                .Take(take)
                .ToListAsync().ConfigureAwait(false);
            return persons;
        }

        /// <summary>
        /// Person のクエリにソートを適用します。sortBy/sortOrder/userId に基づいてソート順を決定します。
        /// reviewScore ソートには userId が必要で、未評価は末尾に配置されます。
        /// </summary>
        private IQueryable<Person> ApplyPersonSort(IQueryable<Person> query, string? sortBy, string? sortOrder, Guid? userId)
        {
            if (!string.IsNullOrWhiteSpace(sortBy))
            {
                var normalizedSortBy = sortBy.ToLowerInvariant();
                var isDescending = sortOrder?.ToLowerInvariant() == "desc";

                if (normalizedSortBy == "id")
                {
                    return isDescending
                        ? query.OrderByDescending(p => p.Id).ThenByDescending(p => p.CreatedAt)
                        : query.OrderBy(p => p.Id).ThenByDescending(p => p.CreatedAt);
                }
                else if (normalizedSortBy == "name")
                {
                    return isDescending
                        ? query.OrderByDescending(p => p.Name).ThenByDescending(p => p.CreatedAt)
                        : query.OrderBy(p => p.Name).ThenByDescending(p => p.CreatedAt);
                }
                else if (normalizedSortBy == "createdat")
                {
                    return isDescending
                        ? query.OrderByDescending(p => p.CreatedAt)
                            .ThenByDescending(p => p.CreatedAt)
                        : query.OrderBy(p => p.CreatedAt)
                            .ThenByDescending(p => p.CreatedAt);
                }
                else if (normalizedSortBy == "reviewscore" && userId.HasValue)
                {
                    // レビュースコアでソート：未評価（レビューなし）は末尾に配置する。
                    // COALESCE を利用して単一の相関サブクエリに集約する。
                    // - 降順: 未評価を 0 に置換 → DESC で 5,4,3,2,1,0（未評価最後）
                    // - 昇順: 未評価を 6 に置換 → ASC で 1,2,3,4,5,6（未評価最後）
                    var uid = userId.Value;
                    return isDescending
                        ? query
                            .OrderByDescending(p => _db.UserPersonReviews
                                .Where(r => r.UserId == uid && r.PersonId == p.Id)
                                .Select(r => (int?)r.Rating).FirstOrDefault() ?? 0)
                            .ThenByDescending(p => p.CreatedAt)
                        : query
                            .OrderBy(p => _db.UserPersonReviews
                                .Where(r => r.UserId == uid && r.PersonId == p.Id)
                                .Select(r => (int?)r.Rating).FirstOrDefault() ?? 6)
                            .ThenByDescending(p => p.CreatedAt);
                }
            }

            // デフォルトソート（Id 昇順）
            return query.OrderBy(p => p.Id).ThenByDescending(p => p.CreatedAt);
        }

        /// <inheritdoc />
        public async Task<Dictionary<string, long>> GetPersonIdsByTmdbIdsAsync(string[] ids, CancellationToken cancellationToken)
        {
            return await _db.ExternalIds
                .Where(item => item.Provider == ExternalProvider.Tmdb && item.PersonId != null && ids.Contains(item.ExternalId))
                .GroupBy(item => item.ExternalId)
                .Select(group => new { ExternalId = group.Key, PersonId = group.Min(item => item.PersonId!.Value) })
                .ToDictionaryAsync(item => item.ExternalId, item => item.PersonId, cancellationToken).ConfigureAwait(false);
        }

        /// <inheritdoc />
        public async Task<long?> FindPersonIdWithoutTmdbIdAsync(string name, CancellationToken cancellationToken)
        {
            // 入力をパラメーターのまま渡し、両辺を SQL の LOWER で小文字化する。
            var candidates = await _db.Persons
                .Where(person => person.Name.ToLower() == EF.Parameter(name).ToLower() &&
                    !person.ExternalIds.Any(item => item.Provider == ExternalProvider.Tmdb))
                .OrderBy(person => person.Id)
                .Select(person => new { person.Id, person.Name })
                .ToListAsync(cancellationToken).ConfigureAwait(false);

            return candidates.FirstOrDefault(person =>
                string.Equals(person.Name, name, StringComparison.OrdinalIgnoreCase))?.Id;
        }

        public async Task<Person> GetPersonByIdAsync(long id)
        {
            var person = await GetPersonByIdOrDefaultAsync(id).ConfigureAwait(false);
            if (person is null)
            {
                throw new KeyNotFoundException("Person not found");
            }
            return person;
        }

        public async Task<Person> AddPersonAsync(Person person)
        {
            var addedPerson = await _db.Persons.AddAsync(person).ConfigureAwait(false);
            await _db.SaveChangesAsync().ConfigureAwait(false);
            return addedPerson.Entity;
        }

        public async Task<List<Person>> AddPersonsAsync(IEnumerable<Person> persons)
        {
            var personList = persons.ToList();
            await _db.Persons.AddRangeAsync(personList).ConfigureAwait(false);
            await _db.SaveChangesAsync().ConfigureAwait(false);
            return personList;
        }

        /// <summary>
        /// 指定された Person 情報で既存レコードを更新します。
        /// 画像（Images）と外部ID（ExternalIds）は差分同期を行い、
        /// - 受信データに存在しない既存エントリは削除、
        /// - Id が未設定の受信エントリは新規追加、
        /// - 同一 Id が存在する場合は該当フィールドのみ更新
        /// します。その他のプロパティ（Name 等）は上書きします。
        /// </summary>
        public async Task<Person> UpdatePersonAsync(Person person)
        {
            var registeredPerson = await GetPersonByIdOrDefaultAsync(person.Id).ConfigureAwait(false);

            if (registeredPerson == null)
            {
                throw new KeyNotFoundException("Person not found");
            }

            // 基本フィールドを更新
            UpdatePersonProperties(person, registeredPerson);

            // 子コレクションは差分同期する
            SyncImages(person, registeredPerson);
            SyncExternalIds(person, registeredPerson);

            await _db.SaveChangesAsync().ConfigureAwait(false);
            return registeredPerson;
        }


        public async Task DeletePersonAsync(long id)
        {
            Person? person = await GetPersonByIdOrDefaultAsync(id).ConfigureAwait(false);

            if (person is null)
            {
                throw new KeyNotFoundException("Person not found");
            }

            _db.ExternalIds.RemoveRange(person.ExternalIds);
            _db.Images.RemoveRange(person.Images);
            _db.Persons.Remove(person);
            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 外部プロバイダーIDを使用して人物を取得します。見つからない場合は例外を投げます。
        /// </summary>
        /// <param name="provider">外部プロバイダー（例：Tmdb, Imdb）</param>
        /// <param name="externalId">外部サービス側のID</param>
        public async Task<Person> GetPersonByExternalIdAsync(ExternalProvider provider, string externalId)
        {
            _logger.LogDebug("GetPersonByExternalIdAsync called with provider={Provider} externalId={ExternalId}", 
                provider, externalId);

            var person = await _db.Persons
                .AsNoTracking()
                .Include(p => p.Images)
                .Include(p => p.ExternalIds)
                .Include(p => p.Tags)
                .Where(p => p.ExternalIds.Any(e => e.Provider == provider && e.ExternalId == externalId))
                .FirstOrDefaultAsync()
                .ConfigureAwait(false);

            if (person is null)
            {
                _logger.LogWarning("Person not found with provider={Provider} externalId={ExternalId}", 
                    provider, externalId);
                throw new KeyNotFoundException($"Person not found with provider={provider} and externalId={externalId}");
            }

            _logger.LogDebug("Found person id={Id} with provider={Provider} externalId={ExternalId}", 
                person.Id, provider, externalId);
            return person;
        }


        /// <summary>
        /// 指定した人物が関わった映画クレジット一覧を取得します。
        /// </summary>
        public async Task<List<Domain.Entities.MovieCredit>> GetMoviesByPersonIdAsync(long personId)
        {
            _logger.LogDebug("GetMoviesByPersonIdAsync called with personId={PersonId}", personId);

            var person = await GetPersonByIdOrDefaultAsync(personId).ConfigureAwait(false);
            if (person is null)
            {
                _logger.LogWarning("Person not found with id={PersonId} when getting movie credits", personId);
                throw new KeyNotFoundException($"Person not found with id={personId}");
            }

            var movieCredits = await _db.MovieCredits
                .AsNoTracking()
                .Include(mc => mc.Movie)
                    .ThenInclude(m => m.Images)
                .Where(mc => mc.PersonId == personId)
                .ToListAsync()
                .ConfigureAwait(false);

            _logger.LogDebug("Found {Count} movie credits for personId={PersonId}", movieCredits.Count, personId);

            return movieCredits;
        }

        /// <summary>
        /// 指定した人物に画像 URL を追加します。
        /// </summary>
        public async Task<Domain.Entities.Image> AddPersonImageAsync(long personId, string imageUrl)
        {
            var person = await GetPersonByIdOrDefaultAsync(personId).ConfigureAwait(false);
            if (person is null)
            {
                throw new KeyNotFoundException($"Person not found with id={personId}");
            }

            var image = new Domain.Entities.Image { Path = imageUrl, PersonId = personId };
            person.Images.Add(image);
            await _db.SaveChangesAsync().ConfigureAwait(false);
            return image;
        }

        /// <summary>
        /// 指定した人物に画像レコードを作成します（Path は後から更新します）。
        /// </summary>
        public async Task<Domain.Entities.Image> CreatePersonImageAsync(long personId, Domain.Entities.ImageSource source)
        {
            var person = await GetPersonByIdOrDefaultAsync(personId).ConfigureAwait(false);
            if (person is null)
            {
                throw new KeyNotFoundException($"Person not found with id={personId}");
            }

            var image = new Domain.Entities.Image
            {
                Path = string.Empty,
                PersonId = personId,
                Source = source,
            };
            person.Images.Add(image);
            await _db.SaveChangesAsync().ConfigureAwait(false);
            return image;
        }

        /// <summary>
        /// 指定した画像レコードの Path を更新します。
        /// </summary>
        public async Task UpdateImagePathAsync(long imageId, string path)
        {
            var image = await _db.Images.FindAsync(imageId).ConfigureAwait(false);
            if (image is null)
            {
                throw new KeyNotFoundException($"Image not found with id={imageId}");
            }

            image.Path = path;
            image.UpdatedAt = DateTime.UtcNow;
            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 指定した画像レコードを削除します。
        /// </summary>
        public async Task DeleteImageByIdAsync(long imageId)
        {
            var image = await _db.Images.FindAsync(imageId).ConfigureAwait(false);
            if (image is null)
            {
                return;
            }

            _db.Images.Remove(image);
            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        /// <summary>
        /// 指定した ID の画像エンティティを取得します。見つからない場合は null を返します。
        /// </summary>
        public async Task<Domain.Entities.Image?> GetImageByIdAsync(long imageId)
        {
            return await _db.Images.FindAsync(imageId).ConfigureAwait(false);
        }

        /// <summary>
        /// 指定した人物のタグ割り当てを、指定した ID の集合で置き換えます。
        /// </summary>
        public async Task SetPersonTagsAsync(long personId, IEnumerable<long> tagIds)
        {
            var existing = _db.PersonTags.Where(pt => pt.PersonId == personId);
            _db.PersonTags.RemoveRange(existing);

            var normalized = tagIds
                .Where(id => id != 0)
                .Distinct()
                .Select(id => new PersonTag { PersonId = personId, TagId = id })
                .ToList();

            if (normalized.Count > 0)
            {
                await _db.PersonTags.AddRangeAsync(normalized).ConfigureAwait(false);
            }

            await _db.SaveChangesAsync().ConfigureAwait(false);
        }

        #region private method
        private async Task<Person?> GetPersonByIdOrDefaultAsync(long id)
        {
            return await _db.Persons
                .Include(p => p.Images).Include(p => p.ExternalIds).Include(p => p.Tags)
                .FirstOrDefaultAsync(v => v.Id.Equals(id))
                .ConfigureAwait(false);
        }

        private static void UpdatePersonProperties(Person person, Person registeredPerson)
        {
            registeredPerson.Name = person.Name;
            registeredPerson.EnglishName = person.EnglishName;
            registeredPerson.Gender = person.Gender;
            registeredPerson.Birthday = person.Birthday;
            registeredPerson.DeathDate = person.DeathDate;
            registeredPerson.Biography = person.Biography;
            registeredPerson.UpdatedAt = DateTime.UtcNow;
        }

        private void SyncImages(Person sourcePerson, Person targetPerson)
        {
            var now = DateTime.UtcNow;
            var sourceImages = sourcePerson.Images ?? new List<Domain.Entities.Image>();
            var sourceImageIds = sourceImages
                .Where(v => v.Id > 0)
                .Select(v => v.Id)
                .ToHashSet();

            foreach (var existingImage in targetPerson.Images
                         .Where(v => v.Id > 0 && !sourceImageIds.Contains(v.Id))
                         .ToList())
            {
                targetPerson.Images.Remove(existingImage);
                _db.Images.Remove(existingImage);
            }

            foreach (var sourceImage in sourceImages)
            {
                if (sourceImage.Id > 0)
                {
                    var existingImage = targetPerson.Images.FirstOrDefault(v => v.Id == sourceImage.Id);
                    if (existingImage == null)
                    {
                        throw new InvalidOperationException($"Image not found for person update. PersonId={targetPerson.Id}, ImageId={sourceImage.Id}");
                    }

                    if (existingImage.Source == ImageSource.LocalStorage && existingImage.Path != sourceImage.Path)
                    {
                        throw new ArgumentException("管理画像の保存先を変更することはできません。");
                    }
                    existingImage.Path = sourceImage.Path;
                    existingImage.Description = sourceImage.Description;
                    existingImage.UpdatedAt = now;
                }
                else
                {
                    targetPerson.Images.Add(new Domain.Entities.Image
                    {
                        Path = sourceImage.Path,
                        Source = ImageSource.External,
                        Description = sourceImage.Description,
                        PersonId = targetPerson.Id,
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                }
            }
        }

        private void SyncExternalIds(Person sourcePerson, Person targetPerson)
        {
            var now = DateTime.UtcNow;
            var sourceExternalIds = sourcePerson.ExternalIds ?? new List<ExternalServiceId>();
            var sourceExternalIdIds = sourceExternalIds
                .Where(v => v.Id > 0)
                .Select(v => v.Id)
                .ToHashSet();

            foreach (var existingExternalId in targetPerson.ExternalIds
                         .Where(v => v.Id > 0 && !sourceExternalIdIds.Contains(v.Id))
                         .ToList())
            {
                targetPerson.ExternalIds.Remove(existingExternalId);
                _db.ExternalIds.Remove(existingExternalId);
            }

            foreach (var sourceExternalId in sourceExternalIds)
            {
                if (sourceExternalId.Id > 0)
                {
                    var existingExternalId = targetPerson.ExternalIds.FirstOrDefault(v => v.Id == sourceExternalId.Id);
                    if (existingExternalId == null)
                    {
                        throw new InvalidOperationException($"ExternalServiceId not found for person update. PersonId={targetPerson.Id}, ExternalServiceId={sourceExternalId.Id}");
                    }

                    existingExternalId.Provider = sourceExternalId.Provider;
                    existingExternalId.ExternalId = sourceExternalId.ExternalId;
                    existingExternalId.Url = sourceExternalId.Url;
                    existingExternalId.UpdatedAt = now;
                }
                else
                {
                    targetPerson.ExternalIds.Add(new ExternalServiceId
                    {
                        PersonId = targetPerson.Id,
                        Provider = sourceExternalId.Provider,
                        ExternalId = sourceExternalId.ExternalId,
                        Url = sourceExternalId.Url,
                        CreatedAt = now,
                        UpdatedAt = now
                    });
                }
            }
        }
        #endregion
    }
}
