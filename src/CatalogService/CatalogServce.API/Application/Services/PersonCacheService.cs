using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Application.Options;
using MovieRegistry.Catalog.API.Domain.Entities;
using System.Text.Json;

namespace MovieRegistry.Catalog.API.Application.Services
{
    /// <summary>
    /// <see cref="IDistributedCache"/> を利用した人物詳細キャッシュの実装。
    /// キーは <c>{prefix}:person:id:{id}</c> および <c>{prefix}:person:external:{provider}:{externalId}</c>。
    /// 接頭辞は設定ファイルの <c>Cache:KeyPrefix</c> で指定する（省略時は <c>movie-collector</c>）。
    /// TTL は設定ファイルの <c>Cache:AbsoluteExpirationMinutes</c> で指定する（デフォルト 30 分）。
    /// </summary>
    public class PersonCacheService : IPersonCacheService
    {
        private readonly IDistributedCache _cache;
        private readonly ILogger<PersonCacheService> _logger;
        private readonly DistributedCacheEntryOptions _cacheEntryOptions;
        private readonly string _keyPrefix;

        public PersonCacheService(IDistributedCache cache, ILogger<PersonCacheService> logger, IOptions<CacheOptions> cacheOptions)
        {
            _cache = cache;
            _logger = logger;
            // 設定ファイルから読み取ったキャッシュ有効期限（絶対期限）を使用する
            _cacheEntryOptions = new DistributedCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(cacheOptions.Value.AbsoluteExpirationMinutes)
            };
            // 設定ファイルから読み取ったキャッシュキー接頭辞（正規化済み）を使用する
            _keyPrefix = cacheOptions.Value.NormalizedKeyPrefix;
        }

        /// <inheritdoc/>
        public async Task<PersonDetailDto?> GetByIdAsync(long id)
        {
            return await GetAsync<PersonDetailDto>(GetIdKey(id)).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public async Task<PersonDetailDto?> GetByExternalIdAsync(ExternalProvider provider, string externalId)
        {
            return await GetAsync<PersonDetailDto>(GetExternalKey(provider, externalId)).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public async Task SetByIdAsync(long id, PersonDetailDto dto)
        {
            await SetAsync(GetIdKey(id), dto).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public async Task SetByExternalIdAsync(ExternalProvider provider, string externalId, PersonDetailDto dto)
        {
            await SetAsync(GetExternalKey(provider, externalId), dto).ConfigureAwait(false);
        }

        /// <inheritdoc/>
        public async Task InvalidateAsync(long personId, IEnumerable<ExternalServiceId> externalIds)
        {
            await _cache.RemoveAsync(GetIdKey(personId)).ConfigureAwait(false);
            foreach (var extId in externalIds)
            {
                await _cache.RemoveAsync(GetExternalKey(extId.Provider, extId.ExternalId)).ConfigureAwait(false);
            }
        }

        private string GetIdKey(long id) => BuildKey("person", "id", id.ToString());

        private string GetExternalKey(ExternalProvider provider, string externalId) => BuildKey("person", "external", provider.ToString(), externalId);

        /// <summary>
        /// 接頭辞を考慮したキャッシュキーを生成します。接頭辞が設定されている場合は <c>{prefix}:{segments}</c>、
        /// 設定されていない場合は <c>{segments}</c> の形式で返します。
        /// </summary>
        private string BuildKey(params string[] segments)
        {
            var key = string.Join(":", segments);
            return string.IsNullOrEmpty(_keyPrefix) ? key : $"{_keyPrefix}:{key}";
        }

        private async Task<T?> GetAsync<T>(string cacheKey) where T : class
        {
            var cached = await _cache.GetStringAsync(cacheKey).ConfigureAwait(false);
            if (cached is null) return null;
            try
            {
                return JsonSerializer.Deserialize<T>(cached);
            }
            catch (JsonException ex)
            {
                // 破損または想定外形式のキャッシュは削除してキャッシュミス扱いで継続する
                _logger.LogWarning(ex, "キャッシュキー '{CacheKey}' のデシリアライズに失敗しました。エントリを削除します。", cacheKey);
                await _cache.RemoveAsync(cacheKey).ConfigureAwait(false);
                return null;
            }
        }

        private async Task SetAsync<T>(string cacheKey, T value)
        {
            await _cache.SetStringAsync(cacheKey, JsonSerializer.Serialize(value), _cacheEntryOptions).ConfigureAwait(false);
        }
    }
}
