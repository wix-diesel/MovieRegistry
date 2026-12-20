using Microsoft.EntityFrameworkCore;
using UserManager.API.Cli;
using UserManager.API.Domain.Entities;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests;

/// <summary>文書取消コマンドの対象と施行日時の境界を検証する。</summary>
public sealed class CancelDocumentCommandSqlServerTests
{
    /// <summary>施行直前だけ取消に成功し、他の版や本文と最初の取消日時を保持する。</summary>
    [SqlServerFact]
    public async Task OnlyPendingRevisionCanBeCancelledOnce()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var effectiveAt = new DateTime(2027, 2, 1, 0, 0, 0, DateTimeKind.Utc);
        db.DocumentVersions.AddRange(
            Revision("Privacy", 1, effectiveAt),
            Revision("Privacy", 2, effectiveAt.AddDays(1)),
            Revision("Terms", 1, effectiveAt));
        await db.SaveChangesAsync(ct);

        var before = effectiveAt.AddTicks(-1);
        Assert.False(await CancelDocumentCommand.CancelAsync(db, "Privacy", 3, before, ct));
        Assert.False(await CancelDocumentCommand.CancelAsync(db, "Privacy", 1, effectiveAt, ct));
        Assert.False(await CancelDocumentCommand.CancelAsync(db, "Privacy", 1, effectiveAt.AddTicks(1), ct));
        Assert.True(await CancelDocumentCommand.CancelAsync(db, "Privacy", 1, before, ct));
        Assert.False(await CancelDocumentCommand.CancelAsync(db, "Privacy", 1, before, ct));

        var saved = await db.DocumentVersions.AsNoTracking().ToListAsync(ct);
        Assert.Equal(3, saved.Count);
        var cancelled = Assert.Single(saved, d => d.CancelledAt != null);
        Assert.Equal(("Privacy", 1), (cancelled.Kind, cancelled.Version));
        Assert.Equal(before, cancelled.CancelledAt);
        Assert.Equal("本文", cancelled.Body);
        Assert.Equal("変更点", cancelled.Changes);
        Assert.Equal(effectiveAt, cancelled.EffectiveAt);

        static DocumentVersion Revision(string kind, int version, DateTime effective) => new()
        {
            Kind = kind, Version = version, Body = "本文", Changes = "変更点",
            PublishedAt = effective.AddDays(-1), EffectiveAt = effective, RequiresAction = true
        };
    }
}
