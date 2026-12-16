using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Services;

/// <summary>放送予定ジョブの映画登録と再実行時の整合性を検証する。</summary>
public sealed class BroadcastImportServiceTests
{
    /// <summary>通常登録で保存した映画の結果を、別スコープから放送予定の確定と再実行に引き継ぐ。</summary>
    [Fact]
    public async Task CompletesBroadcastWithMovieRecordedByNormalRegistration()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        var options = new DbContextOptionsBuilder<MovieDbContext>().UseSqlite(connection).Options;
        var task = Guid.NewGuid();
        await using (var db = new MovieDbContext(options))
        {
            await db.Database.EnsureCreatedAsync(ct);
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            db.Movies.Add(new Movie { Id = 1, Title = "通常登録した映画" });
            await db.SaveChangesAsync(ct);
            var service = new BroadcastImportService(db, TimeProvider.System, NullLogger<BroadcastImportService>.Instance);
            await service.RecordMovieAsync(task, new MovieDetailDto
            {
                Id = 1, Title = "通常登録した映画", ExternalIds = [new() { Provider = ExternalProvider.Tmdb, ExternalId = "550" }]
            }, ct);
            await transaction.CommitAsync(ct);
        }

        await using var restarted = new MovieDbContext(options);
        var broadcast = new BroadcastImportService(restarted, TimeProvider.System, NullLogger<BroadcastImportService>.Instance);
        var start = new DateTimeOffset(2030, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var input = new BroadcastImportItem { TmdbId = 550, Band = "BS", ChannelName = "映画局", StartsAt = start, EndsAt = start.AddHours(2) };
        var rows = new List<BroadcastImportPlanRow> { new(input, new(1, "通常登録した映画"), null) };
        var applied = await broadcast.ApplyAsync(task, rows, ct);
        var replay = await broadcast.ApplyAsync(task, rows, ct);

        applied.IsSuccessful.Should().BeTrue();
        applied.Value.Movies.Should().ContainSingle().Which.ProviderId.Should().Be("550");
        applied.Value.Rows.Should().ContainSingle().Which.MovieSource.Should().Be("TMDB");
        replay.Value.Should().BeEquivalentTo(applied.Value);
        (await restarted.MovieBroadcastSchedules.CountAsync(ct)).Should().Be(1);
    }

    /// <summary>同一ジョブの再実行は最初の結果を返し、放送予定や映画を重複登録しない。</summary>
    [Fact]
    public async Task ReplayPreservesNewMovieHistoryAndSchedules()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        var options = new DbContextOptionsBuilder<MovieDbContext>().UseSqlite(connection).Options;
        await using var db = new MovieDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);
        var service = new BroadcastImportService(db, TimeProvider.System, NullLogger<BroadcastImportService>.Instance);
        var job = Guid.NewGuid();
        var input = new BroadcastImportItem
        {
            Title = "放送から登録する映画", ProductionYear = 2024, Band = "BS", ChannelName = "映画局",
            StartsAt = new DateTimeOffset(2030, 12, 1, 12, 0, 0, TimeSpan.Zero),
            EndsAt = new DateTimeOffset(2030, 12, 1, 14, 0, 0, TimeSpan.Zero)
        };
        var draft = new BroadcastMovieDraft(input.Title, input.Title, null, null, string.Empty, input.ProductionYear, null);
        var original = await service.ApplyAsync(job, [new(input, null, draft), new(input, null, draft)], ct);
        original.IsSuccessful.Should().BeTrue();
        original.Value.Rows.Select(row => row.Status).Should().Equal(RegisterStatus.Success, RegisterStatus.Skipped);
        original.Value.Movies.Should().ContainSingle().Which.Source.Should().Be("JSON");

        await using var restarted = new MovieDbContext(options);
        var afterRestart = new BroadcastImportService(restarted, TimeProvider.System, NullLogger<BroadcastImportService>.Instance);
        var replay = await afterRestart.ApplyAsync(job, [new(input, null, null, "再照合時は未登録扱い")], ct);

        replay.IsSuccessful.Should().BeTrue();
        replay.Value.Should().BeEquivalentTo(original.Value);
        (await restarted.Movies.CountAsync(ct)).Should().Be(1);
        (await restarted.MovieBroadcastSchedules.CountAsync(ct)).Should().Be(1);
    }

    /// <summary>既存の映画や放送予定は変更せず、登録可能な行だけを新規登録する。</summary>
    [Fact]
    public async Task AppliesKnownRowAndSkipsMissingMovie()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        var options = new DbContextOptionsBuilder<MovieDbContext>().UseSqlite(connection).Options;
        await using var db = new MovieDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);
        db.Movies.Add(new Movie { Id = 1, Title = "登録済み映画" });
        await db.SaveChangesAsync(ct);
        var service = new BroadcastImportService(db, TimeProvider.System, NullLogger<BroadcastImportService>.Instance);
        var start = new DateTimeOffset(2030, 12, 1, 12, 0, 0, TimeSpan.Zero);
        var known = new BroadcastImportItem { MovieId = 1, Band = "BS", ChannelName = "映画局", StartsAt = start, EndsAt = start.AddHours(2) };
        var missing = new BroadcastImportItem { MovieId = 2, Band = "BS", ChannelName = "映画局", StartsAt = start, EndsAt = start.AddHours(2) };

        var result = await service.ApplyAsync(Guid.NewGuid(), [new(known, null, null), new(missing, null, null, "未登録")], ct);
        var again = await service.ApplyAsync(Guid.NewGuid(), [new(known, null, null)], ct);

        result.IsSuccessful.Should().BeTrue();
        result.Value.Rows.Select(row => row.Status).Should().Equal(RegisterStatus.Success, RegisterStatus.Skipped);
        result.Value.Movies.Should().BeEmpty();
        again.Value.Rows.Should().ContainSingle().Which.Status.Should().Be(RegisterStatus.Skipped);
        (await db.MovieBroadcastSchedules.CountAsync(ct)).Should().Be(1);
    }
}
