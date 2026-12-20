using Microsoft.EntityFrameworkCore;
using UserManager.API.Application.Services;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;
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

        var result = (await new DocumentStatusService(db, new UserIdentityRepository(db)).GetAsync(null, ct)).Value;
        Assert.InRange(result.EvaluatedAt, start, await clock.SingleAsync(ct));
        Assert.Equal(DateTimeKind.Utc, result.EvaluatedAt.Kind);
        Assert.Equal(new DocumentStatus(1, DocumentActionStatus.Required), result.Terms);
        Assert.Equal(new DocumentStatus(null, DocumentActionStatus.Unavailable), result.Privacy);
    }

    /// <summary>登録者本人の履歴と初版免除だけを文書ごとに適用する。</summary>
    [SqlServerFact]
    public async Task RegisteredUsersHaveIndependentActionsAndExemptions()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var ct = TestContext.Current.CancellationToken;
        var user = new User { Email = "one@example.test", UserName = "利用者1" };
        var other = new User { Email = "two@example.test", UserName = "利用者2" };
        db.Users.AddRange(user, other);
        var start = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var kind in new[] { "Terms", "Privacy" })
        {
            db.DocumentVersions.Add(new DocumentVersion
            {
                Kind = kind, Version = 1, Body = "本文", Changes = "初版",
                PublishedAt = start, EffectiveAt = start, RequiresAction = true
            });
        }
        await db.SaveChangesAsync(ct);

        var service = new DocumentStatusService(db, new UserIdentityRepository(db));
        db.DocumentActions.Add(new DocumentAction
        {
            UserId = user.UserId, Kind = "Terms", Version = 1, Action = "Agree", Source = "Registration"
        });
        db.InitialDocumentExemptions.Add(new InitialDocumentExemption { UserId = other.UserId, Kind = "Privacy" });
        await db.SaveChangesAsync(ct);

        var first = (await service.GetAsync(user.UserId, ct)).Value;
        Assert.Equal(DocumentActionStatus.NotRequired, first.Terms.Status);
        Assert.Equal(DocumentActionStatus.Required, first.Privacy.Status);
        var second = (await service.GetAsync(other.UserId, ct)).Value;
        Assert.Equal(DocumentActionStatus.Required, second.Terms.Status);
        Assert.Equal(DocumentActionStatus.NotRequired, second.Privacy.Status);
    }
}
