using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Integration;

/// <summary>所有レコードからの映画メモ移行を検証する。</summary>
public sealed class SqlServerIdentityMigrationTestsForMovieMemo
{
    private const string Previous = "20261213144524_AddBroadcastImportCommits";
    private const string Separate = "20261219073928_SeparateMovieMemosAndSharing";

    /// <summary>新しいテーブルに本文を移した後で旧列を削除し、復元時には未所有メモを保護する。</summary>
    [Fact]
    public void ScriptCopiesMemosBeforeDroppingColumn()
    {
        using var db = new MovieDbContext(new DbContextOptionsBuilder<MovieDbContext>()
            .UseSqlServer("Server=unused;Database=unused;Trusted_Connection=True").Options);
        var migrator = db.GetService<IMigrator>();
        var up = migrator.GenerateScript(Previous, Separate, MigrationsSqlGenerationOptions.Idempotent);
        var create = up.IndexOf("CREATE TABLE [UserMovieMemos]", StringComparison.Ordinal);
        var copy = up.IndexOf("INSERT INTO [UserMovieMemos]", StringComparison.Ordinal);
        var drop = up.IndexOf("DROP COLUMN [Memo]", StringComparison.Ordinal);
        Assert.True(create >= 0 && create < copy && copy < drop);
        Assert.Contains("WHERE DATALENGTH([Memo]) > 0", up);
        var down = migrator.GenerateScript(Separate, Previous);
        Assert.Contains("THROW 51000", down);
        Assert.Contains("UPDATE o SET o.Memo = m.Memo", down);
    }

    /// <summary>実 SQL Server で同じ映画の複数利用者の本文と所有状態を保ち、空メモを除外する。</summary>
    [MigrationSqlServerFact]
    public async Task PreservesEachOwnersTextWithoutSharing()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("IDENTITY_MIGRATION_TEST_SQLSERVER")!)
        {
            InitialCatalog = $"MovieMemoMigration_{Guid.NewGuid():N}"
        };
        await using var db = new MovieDbContext(new DbContextOptionsBuilder<MovieDbContext>()
            .UseSqlServer(builder.ConnectionString).Options);
        try
        {
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync(Previous, ct);
            var movie = new Movie { Title = "メモ移行" };
            db.Movies.Add(movie);
            await db.SaveChangesAsync(ct);
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            var full = new string('長', 500);
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO UserMovieOwnerships (UserId, MovieId, Memo, CreatedAt, UpdatedAt)
                VALUES ({first}, {movie.Id}, {full}, SYSUTCDATETIME(), SYSUTCDATETIME()),
                       ({second}, {movie.Id}, N' 別の人 ', SYSUTCDATETIME(), SYSUTCDATETIME()),
                       (NEWID(), {movie.Id}, NULL, SYSUTCDATETIME(), SYSUTCDATETIME()),
                       (NEWID(), {movie.Id}, N'', SYSUTCDATETIME(), SYSUTCDATETIME())
                """, ct);
            await migrator.MigrateAsync(Separate, ct);
            var memos = await db.UserMovieMemos.Where(m => m.MovieId == movie.Id)
                .ToDictionaryAsync(m => m.UserId, m => m.Memo, ct);
            Assert.Equal(2, memos.Count);
            Assert.Equal(full, memos[first]);
            Assert.Equal(" 別の人 ", memos[second]);
            Assert.Equal(4, await db.UserMovieOwnerships.CountAsync(ct));
            Assert.False(await db.MovieSharingConsents.AnyAsync(ct));
        }
        finally
        {
            await db.Database.EnsureDeletedAsync(CancellationToken.None);
        }
    }
}
