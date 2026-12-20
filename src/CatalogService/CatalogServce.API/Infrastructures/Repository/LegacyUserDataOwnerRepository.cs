using System.Data;
using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Infrastructures.Repository;

/// <summary>旧所有者の不変な対応をCollector DBだけで管理する。</summary>
public sealed class LegacyUserDataOwnerRepository : ILegacyUserDataOwnerRepository
{
    private readonly MovieDbContext _context;

    /// <summary>CollectorのDBを受け取る。</summary>
    public LegacyUserDataOwnerRepository(MovieDbContext context) => _context = context;

    /// <inheritdoc />
    public async Task<LegacyUserDataOwner?> FindAsync(Guid appUserId, CancellationToken cancellationToken = default) =>
        await _context.LegacyUserDataOwners.AsNoTracking()
            .SingleOrDefaultAsync(x => x.AppUserId == appUserId, cancellationToken);

    /// <inheritdoc />
    public async Task<LegacyUserDataOwner?> FindByDataOwnerIdAsync(Guid dataOwnerId, CancellationToken cancellationToken = default) =>
        await _context.LegacyUserDataOwners.AsNoTracking()
            .SingleOrDefaultAsync(x => x.DataOwnerId == dataOwnerId, cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<LegacyUserDataOwner>> GetAllAsync(CancellationToken cancellationToken = default) =>
        await _context.LegacyUserDataOwners.AsNoTracking().ToListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<IReadOnlyList<Guid>> GetPersonalDataOwnerIdsAsync(CancellationToken cancellationToken = default) =>
        await PersonalDataOwnerIds().ToListAsync(cancellationToken);

    /// <inheritdoc />
    public async Task<LegacyUserDataOwner> AddAsync(LegacyUserDataOwner mapping, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mapping);
        // 二つのID列の交差衝突も検査するため、検査から保存までを直列化する。
        await using var transaction = await _context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var existing = await FindAsync(mapping.AppUserId, cancellationToken);
        if (existing is not null)
        {
            if (existing.DataOwnerId != mapping.DataOwnerId)
                throw new InvalidOperationException("既存の所有者対応は上書きできません。");
            await transaction.CommitAsync(cancellationToken);
            return existing;
        }

        if (await _context.LegacyUserDataOwners.AnyAsync(x =>
                x.DataOwnerId == mapping.DataOwnerId || x.DataOwnerId == mapping.AppUserId ||
                x.AppUserId == mapping.DataOwnerId, cancellationToken) ||
            (mapping.AppUserId != mapping.DataOwnerId &&
             await PersonalDataOwnerIds().AnyAsync(id => id == mapping.AppUserId, cancellationToken)))
            throw new InvalidOperationException("ユーザーIDと所有者IDが衝突しています。");

        _context.LegacyUserDataOwners.Add(mapping);
        try
        {
            await _context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return mapping;
        }
        catch
        {
            _context.Entry(mapping).State = EntityState.Detached;
            throw;
        }
    }

    private IQueryable<Guid> PersonalDataOwnerIds() =>
        _context.UserMovieOwnerships.Select(x => x.UserId)
            .Union(_context.UserMovieMemos.Select(x => x.UserId))
            .Union(_context.MovieSharingConsents.Select(x => x.UserId))
            .Union(_context.MovieSharingExclusions.Select(x => x.UserId))
            .Union(_context.UserMovieWishlists.Select(x => x.UserId))
            .Union(_context.UserMovieReviews.Select(x => x.UserId))
            .Union(_context.UserPersonReviews.Select(x => x.UserId));
}
