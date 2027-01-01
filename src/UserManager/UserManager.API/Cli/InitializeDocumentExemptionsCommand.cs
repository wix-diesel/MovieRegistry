using System.Globalization;
using Microsoft.EntityFrameworkCore;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;

namespace UserManager.API.Cli;

/// <summary>既存ユーザーを両文書の初版だけ免除する。</summary>
internal static class InitializeDocumentExemptionsCommand
{
    internal const string Name = "initialize-document-exemptions";

    /// <summary>切替時に照合したユーザー数を受け取り、実行記録の集計を表示する。</summary>
    internal static async Task<int> RunAsync(string[] args)
    {
        if (args is not [var count] ||
            !int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var expectedUserCount))
        {
            Console.WriteLine("使い方: dotnet UserManager.API.dll initialize-document-exemptions <切替時のユーザー件数>");
            return args is ["--help"] ? 0 : 1;
        }

        try
        {
            using var host = DocumentCommandHost.Build();
            await using var scope = host.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<UserDataSession>();
            var (run, applied) = await CosmosDocumentExemptions.ApplyAsync(db, expectedUserCount, CancellationToken.None);
            var state = applied ? "初版免除を確定しました。" : "初版免除は確定済みです。";
            var capturedAt = DateTime.SpecifyKind(run.CapturedAt, DateTimeKind.Utc);
            Console.WriteLine($"{state} 基準時刻 {capturedAt:O}、対象 {run.UserCount} 件、" +
                $"利用規約 {run.TermsCount} 件、プライバシーポリシー {run.PrivacyCount} 件。");
            return 0;
        }
        catch (InvalidDataException ex)
        {
            Console.Error.WriteLine(ex.Message);
        }
        catch (Exception)
        {
            Console.Error.WriteLine("初版免除の確認に失敗しました。DB 接続と実行記録を確認してください。");
        }
        return 1;
    }

    /// <summary>対象の固定、両文書への登録、実行記録を同一トランザクションで確定する。</summary>
    internal static async Task<(InitialDocumentExemptionRun Run, bool Applied)> ApplyAsync(
        UserDbContext db, int expectedUserCount, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await UserManagementUnitOfWork.LockDocumentVersionAsync(db, "Terms", ct);
        await UserManagementUnitOfWork.LockDocumentVersionAsync(db, "Privacy", ct);

        var previous = await db.InitialDocumentExemptionRuns.AsNoTracking().SingleOrDefaultAsync(ct);
        if (previous is not null)
        {
            if (previous.UserCount != expectedUserCount)
                throw new InvalidDataException("件数には初回実行時に照合したユーザー数を指定してください。");

            await VerifyCountsAsync(db, previous.UserCount, ct);
            await transaction.CommitAsync(ct);
            return (previous, false);
        }

        // Users の集合を確定まで保持する。未登録の招待・申請は別テーブルにある。
        var userCount = await db.Database.SqlQuery<int>($"""
            SELECT COUNT(*) AS [Value] FROM [Users] WITH (TABLOCK, HOLDLOCK)
            """).SingleAsync(ct);
        if (userCount != expectedUserCount)
            throw new InvalidDataException("切替時のユーザー件数が指定と一致しません。");

        var capturedAt = await db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]").SingleAsync(ct);
        var firstEditions = await db.DocumentVersions.CountAsync(
            d => d.Version == 1 && d.CancelledAt == null && capturedAt < d.EffectiveAt, ct);
        if (firstEditions != 2)
            throw new InvalidDataException("未取消の両初版を登録し、施行前に初版免除を実行してください。");
        if (await db.InitialDocumentExemptions.AnyAsync(ct))
            throw new InvalidDataException("実行記録のない初版免除が存在します。DB の状態を確認してください。");

        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO [InitialDocumentExemptions] ([UserId], [Kind], [Version])
            SELECT users.[UserId], kinds.[Kind], 1
            FROM [Users] AS users CROSS JOIN (VALUES (N'Terms'), (N'Privacy')) AS kinds([Kind]);
            """, ct);

        var (termsCount, privacyCount) = await VerifyCountsAsync(db, userCount, ct);
        var run = new InitialDocumentExemptionRun
        {
            CapturedAt = capturedAt,
            UserCount = userCount,
            TermsCount = termsCount,
            PrivacyCount = privacyCount
        };
        db.InitialDocumentExemptionRuns.Add(run);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (run, true);
    }

    private static async Task<(int Terms, int Privacy)> VerifyCountsAsync(
        UserDbContext db, int expectedUserCount, CancellationToken ct)
    {
        var counts = await db.InitialDocumentExemptions.GroupBy(e => e.Kind)
            .Select(group => new { Kind = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.Kind, group => group.Count, ct);
        var terms = counts.GetValueOrDefault("Terms");
        var privacy = counts.GetValueOrDefault("Privacy");
        if (terms != expectedUserCount || privacy != expectedUserCount)
            throw new InvalidDataException("両文書の免除件数が対象ユーザー件数と一致しません。");
        return (terms, privacy);
    }
}
