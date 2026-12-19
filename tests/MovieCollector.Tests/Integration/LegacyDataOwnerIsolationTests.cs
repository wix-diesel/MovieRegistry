using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;
using UserManager.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Integration;

/// <summary>内部GUIDへの単純置換で既存の個人データを失う回帰を防ぐ。</summary>
public sealed class LegacyDataOwnerIsolationTests : IClassFixture<MovieCollectorApiFactory>
{
    private readonly MovieCollectorApiFactory _factory;

    /// <summary>実際のサービス・SQLiteを使うHTTPホストを準備する。</summary>
    public LegacyDataOwnerIsolationTests(MovieCollectorApiFactory factory)
    {
        _factory = factory;
        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<MovieDbContext>().Database.EnsureCreated();
    }

    /// <summary>同一作品・人物に対する別人のデータを参照・更新・削除しない。</summary>
    [Theory]
    [InlineData("ownership")]
    [InlineData("memo")]
    [InlineData("wishlist")]
    [InlineData("review")]
    [InlineData("person-review")]
    public async Task SeparatesLegacyPersonalDataWhenInternalIdDiffersFromOid(string kind)
    {
        var owner = LegacyIdentityFixture.Owner;
        var other = LegacyIdentityFixture.Other;
        await using var profiles = new UserDbContext(new DbContextOptionsBuilder<UserDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        profiles.Users.AddRange(owner.CreateProfile(), other.CreateProfile());
        await profiles.SaveChangesAsync(TestContext.Current.CancellationToken);
        Assert.NotEqual(owner.AppUserId, owner.DataOwnerId);
        Assert.NotEqual(other.AppUserId, other.DataOwnerId);
        Assert.Equal(owner.DataOwnerId, (await profiles.Users.FindAsync([owner.AppUserId], TestContext.Current.CancellationToken))!.EntraObjectId);

        long movieId;
        long personId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
            if (!await db.LegacyUserDataOwners.AnyAsync(TestContext.Current.CancellationToken))
                db.LegacyUserDataOwners.AddRange(
                new LegacyUserDataOwner(owner.AppUserId, owner.DataOwnerId),
                new LegacyUserDataOwner(other.AppUserId, other.DataOwnerId));
            var movie = new Movie { Title = "同じ映画" };
            var person = new Person { Name = "同じ人物" };
            db.AddRange(movie, person);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            movieId = movie.Id;
            personId = person.Id;
            foreach (var identity in new[] { owner, other })
            {
                db.UserMovieOwnerships.Add(new() { UserId = identity.DataOwnerId, MovieId = movieId });
                db.UserMovieMemos.Add(new() { UserId = identity.DataOwnerId, MovieId = movieId, Memo = identity.AppUserId.ToString() });
                db.UserMovieWishlists.Add(new() { UserId = identity.DataOwnerId, MovieId = movieId });
                db.UserMovieReviews.Add(new() { UserId = identity.DataOwnerId, MovieId = movieId, Rating = identity == owner ? 3 : 8 });
                db.UserPersonReviews.Add(new() { UserId = identity.DataOwnerId, PersonId = personId, Rating = identity == owner ? 3 : 8, InternalNote = identity.AppUserId.ToString() });
            }
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        var path = kind == "person-review" ? $"/api/v1/users/me/persons/{personId}/review"
            : $"/api/v1/users/me/movies/{movieId}/{kind}";
        using var ownerClient = _factory.CreateTestClient("MigratedUser");
        using var otherClient = _factory.CreateTestClient("MigratedOtherUser");
        var before = await ReadAsync(otherClient, path);
        Assert.Equal(other.AppUserId, before.GetProperty("userId").GetGuid());
        var own = await ReadAsync(ownerClient, path);
        Assert.Equal(owner.AppUserId, own.GetProperty("userId").GetGuid());
        if (kind is "review" or "person-review")
        {
            Assert.Equal(3, own.GetProperty("rating").GetInt32());
            Assert.Equal(8, before.GetProperty("rating").GetInt32());
        }
        using var saved = kind is "wishlist" or "ownership" ? await ownerClient.PutAsync(path, null, TestContext.Current.CancellationToken)
            : await ownerClient.PutAsJsonAsync(path, new { rating = 5, memo = "更新", internalNote = "更新" }, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var updated = await ReadAsync(ownerClient, path);
        Assert.Equal(owner.AppUserId, updated.GetProperty("userId").GetGuid());
        if (kind is "review" or "person-review") Assert.Equal(5, updated.GetProperty("rating").GetInt32());
        if (kind == "memo") Assert.Equal("更新", updated.GetProperty("memo").GetString());
        if (kind == "person-review") Assert.Equal("更新", updated.GetProperty("internalNote").GetString());
        Assert.Equal(before.ToString(), (await ReadAsync(otherClient, path)).ToString());

        using var deleted = await ownerClient.DeleteAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var missing = await ownerClient.GetAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(before.ToString(), (await ReadAsync(otherClient, path)).ToString());
        using var verificationScope = _factory.Services.CreateScope();
        var stored = verificationScope.ServiceProvider.GetRequiredService<MovieDbContext>();
        Assert.False(await stored.UserMovieOwnerships.AnyAsync(x => x.UserId == owner.AppUserId, TestContext.Current.CancellationToken));
        Assert.False(await stored.UserMovieMemos.AnyAsync(x => x.UserId == owner.AppUserId, TestContext.Current.CancellationToken));
        Assert.False(await stored.UserMovieReviews.AnyAsync(x => x.UserId == owner.AppUserId, TestContext.Current.CancellationToken));
        Assert.False(await stored.UserMovieWishlists.AnyAsync(x => x.UserId == owner.AppUserId, TestContext.Current.CancellationToken));
        Assert.False(await stored.UserPersonReviews.AnyAsync(x => x.UserId == owner.AppUserId, TestContext.Current.CancellationToken));
    }

    private static async Task<JsonElement> ReadAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
    }
}
