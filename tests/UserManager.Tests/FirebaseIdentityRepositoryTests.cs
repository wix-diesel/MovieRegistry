using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.Tests;

/// <summary>外部 ID の検索がメールや旧 OID へ迂回しないことを確認する。</summary>
public class FirebaseIdentityRepositoryTests
{
    /// <summary>発行者・UID・有効状態をすべて照合し、内部 ID をそのまま返す。</summary>
    [Fact]
    public async Task GetActiveFirebaseAsync_RequiresExactIssuerUidAndActiveIdentity()
    {
        var options = new DbContextOptionsBuilder<UserDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new UserDbContext(options);
        var userId = Guid.NewGuid();
        db.UserIdentities.AddRange(
            new UserIdentity { UserId = userId, Issuer = "issuer-a", ExternalUserId = "CaseUid" },
            new UserIdentity { UserId = Guid.NewGuid(), Issuer = "issuer-a", ExternalUserId = "revoked", RevokedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        var repository = new UserIdentityRepository(db);

        (await repository.GetActiveFirebaseAsync("issuer-a", "CaseUid"))!.UserId.Should().Be(userId);
        (await repository.GetActiveForUserAsync(userId))!.ExternalUserId.Should().Be("CaseUid");
        (await repository.GetActiveFirebaseAsync("issuer-b", "CaseUid")).Should().BeNull();
        (await repository.GetActiveFirebaseAsync("issuer-a", "caseuid")).Should().BeNull();
        (await repository.GetActiveFirebaseAsync("issuer-a", "revoked")).Should().BeNull();
        (await repository.GetActiveForUserAsync(Guid.NewGuid())).Should().BeNull();
    }
}
