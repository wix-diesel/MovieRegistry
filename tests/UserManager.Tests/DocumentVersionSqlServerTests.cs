using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Domain.Entities;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests;

/// <summary>文書の版と施行日時に関する SQL Server の制約を検証する。</summary>
public sealed class DocumentVersionSqlServerTests
{
    private static readonly DateTime Effective = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>異なる文書の同時施行、公開と同時の施行、施行直前の取消を許可する。</summary>
    [SqlServerFact]
    public async Task DifferentKindsCanTakeEffectTogether()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var revision = Create("Privacy", 2, false);
        revision.EffectiveAt = Effective.AddDays(1);
        revision.CancelledAt = revision.EffectiveAt.AddTicks(-1);
        db.DocumentVersions.AddRange(Create("Terms"), Create("Privacy"), revision);
        var ct = TestContext.Current.CancellationToken;
        await db.SaveChangesAsync(ct);

        var versions = db.DocumentVersions.AsNoTracking();
        Assert.Equal(2, await versions.CountAsync(d => d.EffectiveAt == Effective, ct));
        var saved = await versions.SingleAsync(d => d.Version == 2, ct);
        Assert.False(saved.RequiresAction);
        Assert.Equal(revision.CancelledAt, saved.CancelledAt);
        Assert.Equal(revision.Body, saved.Body);
        Assert.Equal(revision.Changes, saved.Changes);
    }

    /// <summary>同一文書内の版と施行日時の重複、および不正な必須区分と日時を拒否する。</summary>
    [SqlServerFact]
    public async Task InvalidVersionsAreRejectedByDatabase()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        db.DocumentVersions.Add(Create("Terms"));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var duplicate = Create("Terms");
        duplicate.EffectiveAt = Effective.AddDays(1);
        await RejectAsync(duplicate, "PK_DocumentVersions");
        await RejectAsync(Create("Terms", 2), "IX_DocumentVersions_Kind_EffectiveAt");
        await RejectAsync(Create("Unknown"), "CK_DocumentVersions_Kind");
        await RejectAsync(Create("Privacy", 0), "CK_DocumentVersions_Version");
        await RejectAsync(Create("Privacy", 1, false), "CK_DocumentVersions_RequiresAction");
        var terms = Create("Terms", 2, false);
        terms.EffectiveAt = Effective.AddDays(1);
        await RejectAsync(terms, "CK_DocumentVersions_RequiresAction");

        var late = Create("Privacy");
        late.PublishedAt = Effective.AddTicks(1);
        await RejectAsync(late, "CK_DocumentVersions_PublishedAt");
        foreach (var ticks in new[] { 0, 1 })
        {
            var cancelled = Create("Privacy");
            cancelled.CancelledAt = Effective.AddTicks(ticks);
            await RejectAsync(cancelled, "CK_DocumentVersions_CancelledAt");
        }

        async Task RejectAsync(DocumentVersion document, string constraint)
        {
            await using var context = database.Open();
            context.DocumentVersions.Add(document);
            var error = await Assert.ThrowsAsync<DbUpdateException>(
                () => context.SaveChangesAsync(TestContext.Current.CancellationToken));
            Assert.Contains(constraint, Assert.IsType<SqlException>(error.InnerException).Message);
        }
    }

    /// <summary>公開と同時に施行する版を作成する。</summary>
    private static DocumentVersion Create(string kind, int version = 1, bool requiresAction = true) => new()
    {
        Kind = kind,
        Version = version,
        Body = "本文",
        Changes = "変更点",
        PublishedAt = Effective,
        EffectiveAt = Effective,
        RequiresAction = requiresAction
    };
}
