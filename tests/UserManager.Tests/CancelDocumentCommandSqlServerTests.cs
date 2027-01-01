using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using UserManager.API.Cli;
using UserManager.API.Domain.Entities;
using UserManager.API.Infrastructures.Repository;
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

        var clock = new DatabaseClock();
        await using var context = new UserDbContext(new DbContextOptionsBuilder<UserDbContext>()
            .UseSqlServer(db.Database.GetConnectionString()).AddInterceptors(clock).Options);
        clock.Now = effectiveAt;
        Assert.False(await CancelDocumentCommand.CancelAsync(context, "Privacy", 1, ct));
        clock.Now = effectiveAt.AddTicks(1);
        Assert.False(await CancelDocumentCommand.CancelAsync(context, "Privacy", 1, ct));
        clock.Now = effectiveAt.AddTicks(-1);
        Assert.False(await CancelDocumentCommand.CancelAsync(context, "Privacy", 3, ct));
        Assert.True(await CancelDocumentCommand.CancelAsync(context, "Privacy", 1, ct));
        Assert.False(await CancelDocumentCommand.CancelAsync(context, "Privacy", 1, ct));

        var saved = await db.DocumentVersions.AsNoTracking().ToListAsync(ct);
        Assert.Equal(3, saved.Count);
        var cancelled = Assert.Single(saved, d => d.CancelledAt != null);
        Assert.Equal(("Privacy", 1), (cancelled.Kind, cancelled.Version));
        Assert.Equal(clock.Now, cancelled.CancelledAt);
        Assert.Equal("本文", cancelled.Body);
        Assert.Equal("変更点", cancelled.Changes);
        Assert.Equal(effectiveAt, cancelled.EffectiveAt);
    }

    /// <summary>実際の DB 時刻で施行済みの版を拒否し、施行前の版に取消日時を記録する。</summary>
    [SqlServerFact]
    public async Task CancellationUsesDatabaseUtcTime()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var database = await TestDatabase.CreateAsync();
        await using var db = database.Open();
        var start = await db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]").SingleAsync(ct);
        var pending = Revision("Terms", 2, start.AddDays(1));
        db.DocumentVersions.AddRange(Revision("Terms", 1, start), pending);
        await db.SaveChangesAsync(ct);
        Assert.False(await CancelDocumentCommand.CancelAsync(db, "Terms", 1, ct));
        Assert.True(await CancelDocumentCommand.CancelAsync(db, "Terms", 2, ct));
        var end = await db.Database.SqlQuery<DateTime>($"SELECT SYSUTCDATETIME() AS [Value]").SingleAsync(ct);
        await db.Entry(pending).ReloadAsync(ct);
        Assert.NotNull(pending.CancelledAt);
        Assert.InRange(pending.CancelledAt.Value, start, end);
    }

    /// <summary>指定日時に施行するテスト用の版を生成する。</summary>
    private static DocumentVersion Revision(string kind, int version, DateTime effective) => new()
    {
        Kind = kind, Version = version, Body = "本文", Changes = "変更点",
        PublishedAt = effective.AddDays(-1), EffectiveAt = effective, RequiresAction = true
    };

    /// <summary>境界テストの時刻取得 SQL に限り、DB の現在時刻を固定する。</summary>
    private sealed class DatabaseClock : DbCommandInterceptor
    {
        /// <summary>判定に使用する UTC 時刻。</summary>
        public DateTime Now { get; set; }

        /// <summary>SQL Server の時刻関数を同じ精度のパラメーターに置き換える。</summary>
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("SYSUTCDATETIME()", StringComparison.Ordinal))
            {
                command.CommandText = command.CommandText.Replace("SYSUTCDATETIME()", "@fixedTime", StringComparison.Ordinal);
                command.Parameters.Add(new SqlParameter("@fixedTime", System.Data.SqlDbType.DateTime2) { Value = Now });
            }
            return ValueTask.FromResult(result);
        }
    }
}
