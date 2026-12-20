using Microsoft.EntityFrameworkCore;
using UserManager.API.Application.Services;
using UserManager.API.Domain.Entities;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests;

/// <summary>文書判定のデータ取得と時刻を SQL Server で検証する。</summary>
public sealed class DocumentStatusSqlServerTests
{
    /// <summary>未登録者の判定には DB の UTC 時刻を使い、欠落した文書だけを利用不可にする。</summary>
    [SqlServerFact]
    public async Task UsesDatabaseClockForUnregisteredUser()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var ct = TestContext.Current.CancellationToken;
        var clock = db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]");
        var start = await clock.SingleAsync(ct);
        db.DocumentVersions.Add(new DocumentVersion
        {
            Kind = "Terms", Version = 1, Body = "本文", Changes = "初版",
            PublishedAt = start, EffectiveAt = start, RequiresAction = true
        });
        await db.SaveChangesAsync(ct);

        var result = (await new DocumentStatusService(db).GetAsync(null, ct)).Value;
        Assert.InRange(result.EvaluatedAt, start, await clock.SingleAsync(ct));
        Assert.Equal(DateTimeKind.Utc, result.EvaluatedAt.Kind);
        Assert.Equal(new DocumentStatus(1, DocumentActionStatus.Required), result.Terms);
        Assert.Equal(new DocumentStatus(null, DocumentActionStatus.Unavailable), result.Privacy);
    }
}
