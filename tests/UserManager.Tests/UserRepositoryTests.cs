using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.Tests;

/// <summary>
/// UserRepository のデータ層テスト（InMemory プロバイダ使用）。
/// サマリ算出のアクティブ境界 inclusive・未ログイン除外・Pending 集計を検証する。
/// </summary>
public class UserRepositoryTests
{
    private static UserDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<UserDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new UserDbContext(options);
    }

    private static User MakeUser(string role = "User", string status = "Active", DateTime? lastLogin = null, string? email = null)
        => new()
        {
            UserId = Guid.NewGuid(),
            EntraObjectId = Guid.NewGuid(),
            Email = email ?? $"{Guid.NewGuid():N}@example.com",
            UserName = "ユーザー",
            Role = role,
            Status = status,
            LastLoginAt = lastLogin,
        };

    [Fact]
    public async Task CountActiveAsync_BoundaryIsInclusive_AndExcludesNullAndPending()
    {
        // Arrange
        await using var ctx = CreateContext();
        var threshold = new DateTime(2026, 5, 13, 0, 0, 0, DateTimeKind.Utc);

        ctx.Users.AddRange(
            MakeUser(status: "Active", lastLogin: threshold),                       // ちょうど境界 → 含む
            MakeUser(status: "Active", lastLogin: threshold.AddSeconds(1)),          // 境界より新しい → 含む
            MakeUser(status: "Active", lastLogin: threshold.AddSeconds(-1)),         // 境界より古い → 含まない
            MakeUser(status: "Active", lastLogin: null),                            // 未ログイン → 含まない
            MakeUser(status: "Pending", lastLogin: threshold.AddDays(1)));          // Pending → 含まない
        await ctx.SaveChangesAsync();

        var repo = new UserRepository(ctx);

        // Act
        var activeCount = await repo.CountActiveAsync(threshold);

        // Assert
        activeCount.Should().Be(2);
    }

    [Fact]
    public async Task CountActiveAsync_WithMonthEndThreshold_Works()
    {
        // Arrange: 3/31 起点の 1 か月前は 2/28（カレンダー月差）
        await using var ctx = CreateContext();
        var origin = new DateTime(2026, 3, 31, 0, 0, 0, DateTimeKind.Utc);
        var threshold = origin.AddMonths(-1); // 2026-02-28

        ctx.Users.AddRange(
            MakeUser(status: "Active", lastLogin: threshold),               // 境界 → 含む
            MakeUser(status: "Active", lastLogin: threshold.AddDays(-1)));  // 境界より古い → 含まない
        await ctx.SaveChangesAsync();

        var repo = new UserRepository(ctx);

        // Act
        var activeCount = await repo.CountActiveAsync(threshold);

        // Assert
        threshold.Should().Be(new DateTime(2026, 2, 28, 0, 0, 0, DateTimeKind.Utc));
        activeCount.Should().Be(1);
    }

    [Fact]
    public async Task CountPendingAsync_CountsOnlyPending()
    {
        await using var ctx = CreateContext();
        ctx.Users.AddRange(
            MakeUser(status: "Pending"),
            MakeUser(status: "Pending"),
            MakeUser(status: "Active"));
        await ctx.SaveChangesAsync();
        var repo = new UserRepository(ctx);

        var pending = await repo.CountPendingAsync();

        pending.Should().Be(2);
    }

    [Fact]
    public async Task CountByRoleAsync_CountsByRole()
    {
        await using var ctx = CreateContext();
        ctx.Users.AddRange(
            MakeUser(role: "Admin"),
            MakeUser(role: "Admin"),
            MakeUser(role: "Writer"),
            MakeUser(role: "User"));
        await ctx.SaveChangesAsync();
        var repo = new UserRepository(ctx);

        (await repo.CountByRoleAsync("Admin")).Should().Be(2);
        (await repo.CountByRoleAsync("Writer")).Should().Be(1);
    }

    [Fact]
    public async Task GetPagedAsync_ReturnsPageAndTotal()
    {
        await using var ctx = CreateContext();
        for (var i = 0; i < 25; i++)
        {
            var u = MakeUser();
            u.CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(i);
            ctx.Users.Add(u);
        }
        await ctx.SaveChangesAsync();
        var repo = new UserRepository(ctx);

        var (items, total) = await repo.GetPagedAsync(2, 20);

        total.Should().Be(25);
        items.Should().HaveCount(5); // 2 ページ目は残り 5 件
    }

    [Fact]
    public async Task GetPagedAsync_WhenEmpty_ReturnsEmptyAndZero()
    {
        await using var ctx = CreateContext();
        var repo = new UserRepository(ctx);

        var (items, total) = await repo.GetPagedAsync(1, 20);

        total.Should().Be(0);
        items.Should().BeEmpty();
    }

    [Fact]
    public async Task GetByEmailAsync_ReturnsMatchOrNull()
    {
        await using var ctx = CreateContext();
        ctx.Users.Add(MakeUser(email: "found@example.com"));
        await ctx.SaveChangesAsync();
        var repo = new UserRepository(ctx);

        (await repo.GetByEmailAsync("found@example.com")).Should().NotBeNull();
        (await repo.GetByEmailAsync("missing@example.com")).Should().BeNull();
    }

    [Fact]
    public async Task GetByEntraObjectIdAsync_ReturnsMatchOrNull()
    {
        await using var ctx = CreateContext();
        var user = MakeUser();
        ctx.Users.Add(user);
        await ctx.SaveChangesAsync();
        var repo = new UserRepository(ctx);

        (await repo.GetByEntraObjectIdAsync(user.EntraObjectId!.Value)).Should().NotBeNull();
        (await repo.GetByEntraObjectIdAsync(Guid.NewGuid())).Should().BeNull();
    }

    [Fact]
    public async Task DeleteAsync_RemovesUser()
    {
        await using var ctx = CreateContext();
        var user = MakeUser();
        ctx.Users.Add(user);
        await ctx.SaveChangesAsync();
        var repo = new UserRepository(ctx);

        await repo.DeleteAsync(user);

        (await repo.GetByIdAsync(user.UserId)).Should().BeNull();
    }
}
