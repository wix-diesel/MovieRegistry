using DotNext;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.Services;

/// <summary>UserManagerを参照せずに個人データの所有者を解決する。</summary>
public sealed class LegacyUserDataOwnerResolver : ILegacyUserDataOwnerResolver
{
    private readonly ILegacyUserDataOwnerRepository _repository;

    /// <summary>ローカル対応表のリポジトリを受け取る。</summary>
    public LegacyUserDataOwnerResolver(ILegacyUserDataOwnerRepository repository) => _repository = repository;

    /// <inheritdoc />
    public async Task<Result<Guid>> ResolveAsync(Guid appUserId, CancellationToken cancellationToken = default)
    {
        try
        {
            ValidateId(appUserId);
            var mapping = await _repository.FindAsync(appUserId, cancellationToken);
            var collision = await _repository.FindByDataOwnerIdAsync(appUserId, cancellationToken);
            if (collision is not null && collision.AppUserId != appUserId)
                throw new InvalidOperationException("内部IDが別ユーザーの旧所有者IDと衝突しています。");
            return Result.FromValue(mapping?.DataOwnerId ?? appUserId);
        }
        catch (Exception ex) { return Result.FromException<Guid>(ex); }
    }

    /// <inheritdoc />
    public async Task<Result<bool>> IsMigratedAsync(Guid appUserId, Guid dataOwnerId, CancellationToken cancellationToken = default)
    {
        try
        {
            ValidateId(appUserId);
            ValidateId(dataOwnerId);
            var mapping = await _repository.FindAsync(appUserId, cancellationToken);
            if (mapping is not null && mapping.DataOwnerId != dataOwnerId)
                throw new InvalidOperationException("投入済み対応が移行対象と一致しません。");
            return Result.FromValue(mapping is not null);
        }
        catch (Exception ex) { return Result.FromException<bool>(ex); }
    }

    /// <inheritdoc />
    public async Task<Result<bool>> VerifyMigrationAsync(IReadOnlyCollection<LegacyUserDataOwner> expectedLegacyOwners,
        IReadOnlyCollection<Guid> newAppUserIds, CancellationToken cancellationToken = default)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(expectedLegacyOwners);
            ArgumentNullException.ThrowIfNull(newAppUserIds);
            var expected = expectedLegacyOwners.ToDictionary(x => x.AppUserId, x => x.DataOwnerId);
            var owners = expectedLegacyOwners.ToDictionary(x => x.DataOwnerId, x => x.AppUserId);
            var canonicalIds = expected.Keys.Concat(newAppUserIds).ToArray();
            foreach (var id in canonicalIds)
            {
                ValidateId(id);
                if (owners.TryGetValue(id, out var other) && other != id)
                    throw new InvalidOperationException("内部IDと旧所有者IDが交差しています。");
            }
            if (canonicalIds.Distinct().Count() != canonicalIds.Length)
                throw new InvalidOperationException("移行対象の内部IDが重複しています。");

            var actual = await _repository.GetAllAsync(cancellationToken);
            if (actual.Count != expected.Count || actual.Any(x =>
                    !expected.TryGetValue(x.AppUserId, out var ownerId) || ownerId != x.DataOwnerId))
                throw new InvalidOperationException("旧所有者対応に未投入・不一致・対象外の行があります。");

            var knownOwners = owners.Keys.Concat(newAppUserIds).ToHashSet();
            if ((await _repository.GetPersonalDataOwnerIdsAsync(cancellationToken)).Any(id => !knownOwners.Contains(id)))
                throw new InvalidOperationException("対応するユーザーがない個人データがあります。");
            return Result.FromValue(true);
        }
        catch (Exception ex) { return Result.FromException<bool>(ex); }
    }

    private static void ValidateId(Guid id)
    {
        if (id == Guid.Empty) throw new ArgumentException("ユーザーIDは必須です。", nameof(id));
    }
}
