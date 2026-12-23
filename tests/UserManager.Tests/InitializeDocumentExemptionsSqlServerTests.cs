using Microsoft.EntityFrameworkCore;
using UserManager.API.Cli;
using UserManager.API.Domain.Entities;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests;

/// <summary>初版免除の確定、再実行、途中失敗時の取消を SQL Server で検証する。</summary>
public sealed class InitializeDocumentExemptionsSqlServerTests
{
    /// <summary>並行実行でも既存内部 ID だけを確定し、招待・申請・後から登録したユーザーを除く。</summary>
    [SqlServerFact]
    public async Task CapturesExistingUsersExactlyOnceWithoutDocumentActions()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var existing = new User { Email = "existing@example.test", UserName = "既存利用者" };
        var legacy = new User { Email = "legacy@example.test", UserName = "旧利用者", Status = UserStatuses.Pending };
        var now = await db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]").SingleAsync(ct);
        db.Users.AddRange(existing, legacy);
        db.DocumentVersions.AddRange(FirstEdition("Terms", now), FirstEdition("Privacy", now));
        await db.SaveChangesAsync(ct);
        db.UserInvitations.AddRange(
            new UserInvitation
            {
                Email = "unclaimed@example.test", TokenHash = new byte[32],
                CreatedBy = existing.UserId, ExpiresAt = now.AddDays(1)
            },
            new UserInvitation
            {
                Email = "claimed@example.test", TokenHash = Enumerable.Repeat((byte)1, 32).ToArray(),
                CreatedBy = existing.UserId, ExpiresAt = now.AddDays(1), ClaimedAt = now,
                CandidateIssuer = "https://securetoken.google.com/fixture", CandidateFirebaseUid = "fixture-claim"
            });
        await db.SaveChangesAsync(ct);

        await using var concurrent = database.Open();
        var both = await Task.WhenAll(
            InitializeDocumentExemptionsCommand.ApplyAsync(db, 2, ct),
            InitializeDocumentExemptionsCommand.ApplyAsync(concurrent, 2, ct));
        var applied = Assert.Single(both, result => result.Applied).Run;
        Assert.Equal((2, 2, 2), (applied.UserCount, applied.TermsCount, applied.PrivacyCount));
        Assert.Equal(applied.CapturedAt, Assert.Single(both, result => !result.Applied).Run.CapturedAt);
        Assert.InRange(applied.CapturedAt, now,
            await db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]").SingleAsync(ct));

        var later = new User { Email = "later@example.test", UserName = "切替後の利用者" };
        db.Users.Add(later);
        await db.SaveChangesAsync(ct);
        await Assert.ThrowsAsync<InvalidDataException>(
            () => InitializeDocumentExemptionsCommand.ApplyAsync(db, 3, ct));
        Assert.False((await InitializeDocumentExemptionsCommand.ApplyAsync(db, 2, ct)).Applied);
        var exemptions = await db.InitialDocumentExemptions.AsNoTracking().ToListAsync(ct);
        Assert.Equal(4, exemptions.Count);
        foreach (var id in new[] { existing.UserId, legacy.UserId })
            Assert.Equal([("Privacy", 1), ("Terms", 1)], exemptions.Where(row => row.UserId == id)
                .OrderBy(row => row.Kind).Select(row => (row.Kind, row.Version)).ToArray());
        Assert.DoesNotContain(exemptions, row => row.UserId == later.UserId);
        Assert.Empty(await db.DocumentActions.ToListAsync(ct));
        Assert.Single(await db.InitialDocumentExemptionRuns.AsNoTracking().ToListAsync(ct));
    }

    /// <summary>照合件数の相違や初版不足を拒否し、実行記録の保存失敗で免除もすべて取り消す。</summary>
    [SqlServerFact]
    public async Task RollsBackExemptionsWhenReceiptWriteFails()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var now = await db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]").SingleAsync(ct);
        db.Users.Add(new User { Email = "fixture@example.test", UserName = "既存利用者" });
        db.DocumentVersions.Add(FirstEdition("Terms", now));
        await db.SaveChangesAsync(ct);
        await Assert.ThrowsAsync<InvalidDataException>(() => InitializeDocumentExemptionsCommand.ApplyAsync(db, 0, ct));
        await Assert.ThrowsAsync<InvalidDataException>(() => InitializeDocumentExemptionsCommand.ApplyAsync(db, 1, ct));
        db.DocumentVersions.Add(FirstEdition("Privacy", now));
        await db.SaveChangesAsync(ct);

        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE [InitialDocumentExemptionRuns] ADD CONSTRAINT [CK_Fixture_ReceiptFailure] CHECK ([Id] <> 1);
            """, ct);
        await using (var attempt = database.Open())
            await Assert.ThrowsAsync<DbUpdateException>(
                () => InitializeDocumentExemptionsCommand.ApplyAsync(attempt, 1, ct));

        Assert.Empty(await db.InitialDocumentExemptions.ToListAsync(ct));
        Assert.Empty(await db.InitialDocumentExemptionRuns.ToListAsync(ct));
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE [InitialDocumentExemptionRuns] DROP CONSTRAINT [CK_Fixture_ReceiptFailure];
            """, ct);
        Assert.True((await InitializeDocumentExemptionsCommand.ApplyAsync(db, 1, ct)).Applied);
        Assert.Equal(2, await db.InitialDocumentExemptions.CountAsync(ct));
        Assert.Empty(await db.DocumentActions.ToListAsync(ct));
    }

    private static DocumentVersion FirstEdition(string kind, DateTime now) => new()
    {
        Kind = kind, Version = 1, Body = "検証用本文", Changes = "初版",
        PublishedAt = now, EffectiveAt = now.AddDays(1), RequiresAction = true
    };
}
