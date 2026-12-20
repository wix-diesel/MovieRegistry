using DotNext;
using Microsoft.EntityFrameworkCore;
using MovieCollector.Shared.Authorization;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieRegistry.Catalog.API.Application.Services;

/// <summary>一括共有への同意状態。</summary>
public sealed record MovieSharingSetting(bool Enabled);

/// <summary>本人の一括設定と作品別の除外状態。</summary>
public sealed record MovieSharingState(bool Enabled, bool Excluded);

/// <summary>映画詳細で公開するフレンドの別名。</summary>
public sealed record FriendOwner(string DisplayName);

/// <summary>共有された映画の基本情報。Owned は閲覧者自身の所有状態。</summary>
public sealed record SharedMovie(long Id, string Title, string OriginalTitle, DateOnly ReleasedDate,
    string? PosterUrl, bool Owned);

/// <summary>共有対象を絞り込んだ後の一覧と総件数。</summary>
public sealed record SharedMoviePage(SharedMovie[] Items, int TotalCount, int Page, int PageSize);

/// <summary>所有映画の共有設定を管理し、相互登録と公開同意を照合する。</summary>
public sealed class MovieSharingService(MovieDbContext db, UserAuthorizationClient authorization)
{
    /// <summary>本人の同意状態を取得する。変更指定がある場合だけ更新する。</summary>
    public Task<Result<MovieSharingSetting>> ConsentAsync(Guid ownerId, bool? enabled, CancellationToken ct) =>
        RunAsync(async () =>
        {
            var current = await db.MovieSharingConsents.SingleOrDefaultAsync(x => x.UserId == ownerId, ct);
            if (enabled is true && current is null)
                db.MovieSharingConsents.Add(new MovieSharingConsent { UserId = ownerId, EnabledAtUtc = DateTime.UtcNow });
            else if (enabled is false && current is not null)
                db.MovieSharingConsents.Remove(current);
            else
                return new MovieSharingSetting(current is not null);

            await db.SaveChangesAsync(ct);
            return new MovieSharingSetting(enabled.Value);
        });

    /// <summary>本人の作品別設定を取得する。除外設定は一括設定と所有レコードから独立させる。</summary>
    public Task<Result<MovieSharingState>> MovieStateAsync(Guid ownerId, long movieId, bool? excluded, CancellationToken ct) =>
        RunAsync(async () =>
        {
            if (!await db.Movies.AnyAsync(m => m.Id == movieId, ct))
                throw new KeyNotFoundException();

            var enabled = await db.MovieSharingConsents.AnyAsync(c => c.UserId == ownerId, ct);
            var current = await db.MovieSharingExclusions.SingleOrDefaultAsync(
                x => x.UserId == ownerId && x.MovieId == movieId, ct);
            if (excluded is true && current is null)
                db.MovieSharingExclusions.Add(new MovieSharingExclusion { UserId = ownerId, MovieId = movieId });
            else if (excluded is false && current is not null)
                db.MovieSharingExclusions.Remove(current);
            else
                return new MovieSharingState(enabled, current is not null);

            await db.SaveChangesAsync(ct);
            return new MovieSharingState(enabled, excluded.Value);
        });

    /// <summary>対象映画の公開を許可している相互フレンドの別名だけを返す。</summary>
    public Task<Result<FriendOwner[]>> GetOwnersAsync(Guid viewerId, string token, long movieId, CancellationToken ct) =>
        RunAsync(async () =>
        {
            var friends = await GetFriendsByOwnerAsync(viewerId, token, ct);
            if (friends.Count == 0) return Array.Empty<FriendOwner>();

            var ids = friends.Keys.ToArray();
            var owners = await SharedOwnerships()
                .Where(x => x.MovieId == movieId && ids.Contains(x.UserId))
                .Select(x => x.UserId).ToArrayAsync(ct);
            return owners.Select(id => new FriendOwner(friends[id].DisplayName))
                .OrderBy(f => f.DisplayName, StringComparer.Ordinal).ToArray();
        });

    /// <summary>相互フレンドの共有作品を、本人の所有状態で絞り込んでからページ分割する。</summary>
    public Task<Result<SharedMoviePage>> GetMoviesAsync(Guid viewerId, Guid viewerOwnerId, string token, Guid friendId,
        int page, int pageSize, bool unownedOnly, CancellationToken ct) => RunAsync(async () =>
    {
        var friends = await GetFriendsByOwnerAsync(viewerId, token, ct);
        var ownerId = friends.SingleOrDefault(pair => pair.Value.UserId == friendId).Key;
        if (ownerId == Guid.Empty) throw new KeyNotFoundException();

        var owned = db.UserMovieOwnerships.Where(x => x.UserId == viewerOwnerId).Select(x => x.MovieId);
        var query = SharedOwnerships().Where(x => x.UserId == ownerId);
        if (unownedOnly)
            query = query.Where(x => !owned.Contains(x.MovieId));

        var count = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.Movie!.Title).ThenBy(x => x.MovieId)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new SharedMovie(x.MovieId, x.Movie!.Title, x.Movie.OriginalTitle, x.Movie.ReleasedDate,
                x.Movie.Images.Where(i => i.ProcessingStatus == "Ready").OrderBy(i => i.Id)
                    .Select(i => i.Path).FirstOrDefault(),
                owned.Contains(x.MovieId))).ToArrayAsync(ct);
        return new SharedMoviePage(items, count, page, pageSize);
    });

    private IQueryable<UserMovieOwnership> SharedOwnerships() =>
        db.UserMovieOwnerships.AsNoTracking().Where(x =>
            db.MovieSharingConsents.Any(c => c.UserId == x.UserId) &&
            !db.MovieSharingExclusions.Any(e => e.UserId == x.UserId && e.MovieId == x.MovieId));

    private async Task<Dictionary<Guid, FriendIdentity>> GetFriendsByOwnerAsync(
        Guid viewerId, string token, CancellationToken ct)
    {
        var friends = await authorization.GetFriendsAsync(token, ct)
            ?? throw new InvalidOperationException("フレンド関係を確認できませんでした。");
        var mutual = friends.Where(f => f.UserId != viewerId).DistinctBy(f => f.UserId).ToArray();
        if (mutual.Length == 0) return [];

        // LegacyUserDataOwnerResolver と同じ衝突検査を全員分まとめて行う。
        var ids = mutual.Select(f => f.UserId).ToArray();
        var mappings = await db.LegacyUserDataOwners.AsNoTracking()
            .Where(m => ids.Contains(m.AppUserId) || ids.Contains(m.DataOwnerId))
            .ToDictionaryAsync(m => m.AppUserId, m => m.DataOwnerId, ct);
        if (mappings.Any(m => m.Key != m.Value && ids.Contains(m.Value)))
            throw new InvalidOperationException("利用者の保存先を確認できませんでした。");

        return mutual.ToDictionary(f => mappings.GetValueOrDefault(f.UserId, f.UserId));
    }

    private static async Task<Result<T>> RunAsync<T>(Func<Task<T>> action)
    {
        try { return Result.FromValue(await action()); }
        catch (Exception ex) when (ex is not OperationCanceledException) { return Result.FromException<T>(ex); }
    }
}
