using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MovieCollector.Shared.DTOs;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Integration;

public sealed partial class FirebasePersonalDataTests
{
    /// <summary>未所有で保存した本文を所有登録・再登録・解除で維持し、メモの削除も所有と独立させる。</summary>
    [Fact]
    public async Task MemoAndOwnershipChangesRemainIndependent()
    {
        await using var factory = new FirebaseCollectorFactory(keys.First);
        using var client = CreateClient(factory);
        var (first, second, _, _) = await SeedAsync(factory);
        var token = Token(Owner.AppUserId);
        var movie = $"{Me}/movies/{second}";
        var memo = new string('本', 500);
        using var saved = await SendAsync(client, HttpMethod.Put, movie + "/memo", token, new { memo });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        using var unowned = await SendAsync(client, HttpMethod.Get, movie + "/ownership", token);
        Assert.Equal(HttpStatusCode.NotFound, unowned.StatusCode);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var owned = await SendAsync(client, HttpMethod.Put, movie + "/ownership", token);
            Assert.Equal(HttpStatusCode.OK, owned.StatusCode);
            Assert.False((await ReadAsync<JsonElement>(owned)).TryGetProperty("memo", out _));
            Assert.Equal(memo, (await GetAsync<UserMovieMemoDto>(client, movie + "/memo", token)).Memo);
        }
        using var removed = await SendAsync(client, HttpMethod.Delete, movie + "/ownership", token);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(memo, (await GetAsync<UserMovieMemoDto>(client, movie + "/memo", token)).Memo);

        foreach (var movieId in new[] { first, second })
        {
            using var deleted = await SendAsync(client, HttpMethod.Delete, $"{Me}/movies/{movieId}/memo", token);
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        Assert.Equal(first, await db.UserMovieOwnerships.Where(o => o.UserId == Owner.DataOwnerId).Select(o => o.MovieId).SingleAsync(Ct));
        Assert.Empty(await db.UserMovieMemos.Where(m => m.UserId == Owner.DataOwnerId).ToListAsync(Ct));
        Assert.Equal(2, await db.UserMovieWishlists.CountAsync(w => w.UserId == Owner.DataOwnerId, Ct));
        Assert.Equal(new[] { 2, 9 }, await db.UserMovieReviews.Where(r => r.UserId == Owner.DataOwnerId)
            .OrderBy(r => r.MovieId).Select(r => r.Rating).ToArrayAsync(Ct));
    }

    /// <summary>不正な本文や存在しない作品への保存を拒否し、保存済みのメモを保持する。</summary>
    [Fact]
    public async Task InvalidMemoRequestsLeaveSavedTextIntact()
    {
        await using var factory = new FirebaseCollectorFactory(keys.First);
        using var client = CreateClient(factory);
        var (first, _, _, _) = await SeedAsync(factory);
        var token = Token(Owner.AppUserId);
        var path = $"{Me}/movies/{first}/memo";
        foreach (var memo in new string?[] { null, "", "  ", new string('字', 501) })
        {
            using var invalid = await SendAsync(client, HttpMethod.Put, path, token, new { memo });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }
        using var missing = await SendAsync(client, HttpMethod.Put, $"{Me}/movies/999999/memo", token, new { memo = "本文" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("本人", (await GetAsync<UserMovieMemoDto>(client, path, token)).Memo);
    }
}
