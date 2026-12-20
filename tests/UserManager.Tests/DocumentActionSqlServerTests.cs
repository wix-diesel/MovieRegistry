using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Domain.Entities;
using TestDatabase = UserManager.Tests.FirebaseIdentitySqlServerTests.TestDatabase;

namespace UserManager.Tests;

/// <summary>文書の操作履歴と初版免除の制約を検証する。</summary>
public sealed class DocumentActionSqlServerTests
{
    /// <summary>文書種別に合う操作と初版免除を保存し、重複、不正な参照、連鎖削除を拒否する。</summary>
    [SqlServerFact]
    public async Task HistoryAndExemptionsEnforceDocumentAndUserConstraints()
    {
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var ct = TestContext.Current.CancellationToken;
        var user = new User { Email = "user@example.test", UserName = "利用者" };
        var exemptUser = new User { Email = "exempt@example.test", UserName = "免除対象者" };
        db.Users.AddRange(user, exemptUser);
        await db.SaveChangesAsync(ct);
        await RejectAsync(Exemption(1), "FK_InitialDocumentExemptions_DocumentVersions");

        var start = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var (kind, version) in new[] { ("Terms", 1), ("Terms", 2), ("Privacy", 1) })
        {
            db.DocumentVersions.Add(new DocumentVersion
            {
                Kind = kind, Version = version, Body = "本文", Changes = "変更点",
                PublishedAt = start, EffectiveAt = start.AddDays(version), RequiresAction = true
            });
        }
        await db.SaveChangesAsync(ct);

        DocumentAction ActionFor(string kind, string action) => new()
        {
            UserId = user.UserId, Kind = kind, Version = 1, Action = action, Source = "Registration"
        };
        InitialDocumentExemption Exemption(int version) => new()
        {
            UserId = exemptUser.UserId, Kind = "Terms", Version = version
        };

        await RejectAsync(ActionFor("Privacy", "Agree"), "CK_DocumentActions_Action");
        await RejectAsync(ActionFor("Terms", "Acknowledge"), "CK_DocumentActions_Action");
        var blankSource = ActionFor("Terms", "Agree");
        blankSource.Source = "   ";
        await RejectAsync(blankSource, "CK_DocumentActions_Source");
        await RejectAsync(Exemption(2), "CK_InitialDocumentExemptions_Version");
        var unknownExemption = Exemption(1);
        unknownExemption.UserId = Guid.NewGuid();
        await RejectAsync(unknownExemption, "FK_InitialDocumentExemptions_Users");
        var unknown = ActionFor("Terms", "Agree");
        unknown.UserId = Guid.NewGuid();
        await RejectAsync(unknown, "FK_DocumentActions_Users");
        var missing = ActionFor("Privacy", "Acknowledge");
        missing.Version = 2;
        await RejectAsync(missing, "FK_DocumentActions_DocumentVersions");

        db.DocumentActions.Add(ActionFor("Privacy", "Acknowledge"));
        db.InitialDocumentExemptions.Add(Exemption(1));
        await db.SaveChangesAsync(ct);
        var saved = await db.DocumentActions.AsNoTracking().SingleAsync(ct);
        Assert.Equal(DateTimeKind.Utc, saved.ActedAt.Kind);
        Assert.Equal("Registration", saved.Source);
        await RejectAsync(ActionFor("Privacy", "Acknowledge"), "PK_DocumentActions");
        await RejectAsync(Exemption(1), "PK_InitialDocumentExemptions");

        foreach (var kind in new[] { "Terms", "Privacy" })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() => db.DocumentVersions
                .Where(d => d.Kind == kind && d.Version == 1).ExecuteDeleteAsync(ct));
            Assert.Equal(547, error.Number);
        }
        foreach (var userId in new[] { user.UserId, exemptUser.UserId })
        {
            var deletion = await Assert.ThrowsAsync<SqlException>(() =>
                db.Users.Where(u => u.UserId == userId).ExecuteDeleteAsync(ct));
            Assert.Equal(547, deletion.Number);
        }

        var updatedTerms = ActionFor("Terms", "Agree");
        updatedTerms.Version = 2;
        db.DocumentActions.AddRange(ActionFor("Terms", "Agree"), updatedTerms);
        await db.SaveChangesAsync(ct);
        var versions = await db.DocumentActions
            .Where(a => a.UserId == user.UserId && a.Kind == "Terms")
            .OrderBy(a => a.Version).Select(a => a.Version).ToArrayAsync(ct);
        Assert.Equal(new[] { 1, 2 }, versions);

        async Task RejectAsync(object row, string constraint)
        {
            await using var context = database.Open();
            context.Add(row);
            var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(ct));
            Assert.Contains(constraint, Assert.IsType<SqlException>(error.InnerException).Message);
        }
    }
}
