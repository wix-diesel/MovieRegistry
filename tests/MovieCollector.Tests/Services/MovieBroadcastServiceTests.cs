using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Services;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Services;

/// <summary>映画の放送予定の動作を検証します。</summary>
public class MovieBroadcastServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-01T00:00:00Z");
    private sealed class FixedTime : TimeProvider
    {
        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static MovieDbContext Database() => new(new DbContextOptionsBuilder<MovieDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static MovieBroadcastService Service(MovieDbContext db) => new(db, new FixedTime(), NullLogger<MovieBroadcastService>.Instance);

    private static MovieBroadcastWriteDto Input() => new()
    {
        Band = "BS", ChannelName = "映画チャンネル", ChannelNumber = "193ch", Audio = "Subtitled",
        StartsAt = DateTimeOffset.Parse("2026-11-03T22:00:00+09:00"), EndsAt = DateTimeOffset.Parse("2026-11-04T00:30:00+09:00"),
        ProgramUrl = "https://example.com/program/1", IsFree = false, Quality = "HD",
    };

    private static async Task Seed(MovieDbContext db)
    {
        db.Movies.AddRange(new Movie { Id = 1, Title = "映画1", OriginalTitle = "Movie 1" }, new Movie { Id = 2, Title = "映画2", OriginalTitle = "Movie 2" });
        await db.SaveChangesAsync();
    }

    /// <summary>放送予定の処理結果と境界条件を検証します。</summary>
    [Fact]
    public async Task 放送中と今後30日間の予定だけを開始順に返す()
    {
        using var db = Database();
        await Seed(db);
        var rows = new[]
        {
            new MovieBroadcastSchedule { MovieId = 1, ChannelName = "翌週", Band = "BS", StartsAtUtc = Now.AddDays(7).UtcDateTime, EndsAtUtc = Now.AddDays(7).AddHours(2).UtcDateTime },
            new MovieBroadcastSchedule { MovieId = 1, ChannelName = "放送中", Band = "CS", StartsAtUtc = Now.AddMinutes(-10).UtcDateTime, EndsAtUtc = Now.AddMinutes(10).UtcDateTime },
            new MovieBroadcastSchedule { MovieId = 1, ChannelName = "終了済み", Band = "BS", StartsAtUtc = Now.AddHours(-2).UtcDateTime, EndsAtUtc = Now.UtcDateTime },
            new MovieBroadcastSchedule { MovieId = 1, ChannelName = "期間外", Band = "CS", StartsAtUtc = Now.AddDays(30).UtcDateTime, EndsAtUtc = Now.AddDays(30).AddHours(2).UtcDateTime },
            new MovieBroadcastSchedule { MovieId = 2, ChannelName = "別の映画", Band = "BS", StartsAtUtc = Now.AddHours(1).UtcDateTime, EndsAtUtc = Now.AddHours(3).UtcDateTime },
        };
        db.MovieBroadcastSchedules.AddRange(rows);
        await db.SaveChangesAsync();
        var result = await Service(db).GetUpcomingAsync(1);
        result.IsSuccessful.Should().BeTrue();
        result.Value.Items.Select(x => x.ChannelName).Should().Equal("放送中", "翌週");
        result.Value.From.Should().Be(Now);
        result.Value.Until.Should().Be(Now.AddDays(30));
    }

    /// <summary>放送予定の処理結果と境界条件を検証します。</summary>
    [Fact]
    public async Task 登録更新削除と映画IDによる隔離を確認できる()
    {
        using var db = Database();
        await Seed(db);
        var service = Service(db);
        var input = Input();
        input.ChannelName = " 映画チャンネル ";
        var created = await service.CreateAsync(1, input);
        created.IsSuccessful.Should().BeTrue();
        created.Value.ChannelName.Should().Be("映画チャンネル");
        created.Value.StartsAt.Should().Be(input.StartsAt.ToUniversalTime());
        created.Value.StartsAt.Offset.Should().Be(TimeSpan.Zero);
        created.Value.EndsAt.Should().Be(input.EndsAt.ToUniversalTime());

        var wrongMovie = await service.UpdateAsync(2, created.Value.Id, input);
        wrongMovie.Error.Should().BeOfType<KeyNotFoundException>();
        var wrongDelete = await service.DeleteAsync(2, created.Value.Id);
        wrongDelete.Error.Should().BeOfType<KeyNotFoundException>();

        input.ChannelName = "更新後";
        var updated = await service.UpdateAsync(1, created.Value.Id, input);
        updated.IsSuccessful.Should().BeTrue();
        db.ChangeTracker.Clear();
        var read = await service.GetUpcomingAsync(1);
        read.Value.Items.Single().ChannelName.Should().Be("更新後");
        var removed = await service.DeleteAsync(1, created.Value.Id);
        removed.IsSuccessful.Should().BeTrue();
        (await service.GetUpcomingAsync(1)).Value.Items.Should().BeEmpty();
    }

    /// <summary>放送予定の処理結果と境界条件を検証します。</summary>
    [Theory]
    [InlineData("band")]
    [InlineData("name")]
    [InlineData("end")]
    [InlineData("start")]
    [InlineData("audio")]
    [InlineData("url")]
    [InlineData("credentials")]
    [InlineData("number")]
    [InlineData("quality")]
    public async Task 不正な入力は保存しない(string field)
    {
        using var db = Database();
        await Seed(db);
        var input = Input();
        switch (field)
        {
            case "band": input.Band = "地上波"; break;
            case "name": input.ChannelName = " "; break;
            case "end": input.EndsAt = input.StartsAt; break;
            case "start": input.StartsAt = default; break;
            case "audio": input.Audio = "invalid"; break;
            case "url": input.ProgramUrl = "javascript:alert(1)"; break;
            case "credentials": input.ProgramUrl = "https://user:password@example.com/program"; break;
            case "number": input.ChannelNumber = new string('1', 17); break;
            case "quality": input.Quality = new string('a', 21); break;
        }
        var result = await Service(db).CreateAsync(1, input);
        result.IsSuccessful.Should().BeFalse();
        result.Error.Should().BeAssignableTo<ArgumentException>();
        db.MovieBroadcastSchedules.Should().BeEmpty();
    }

    /// <summary>日時の欠落と前後関係を区別し、不正な登録・更新を保存しないことを検証します。</summary>
    [Theory]
    [InlineData("start", "開始日時を指定してください。")]
    [InlineData("end", "終了日時を指定してください。")]
    [InlineData("both", "開始日時を指定してください。")]
    [InlineData("equal", "終了日時は開始日時より後にしてください。")]
    [InlineData("before", "終了日時は開始日時より後にしてください。")]
    public async Task 日時の入力状態に応じたエラーを登録と更新で返す(string field, string expectedMessage)
    {
        using var db = Database();
        await Seed(db);
        var service = Service(db);
        var original = Input();
        var saved = await service.CreateAsync(1, original);
        saved.IsSuccessful.Should().BeTrue();
        var input = Input();
        switch (field)
        {
            case "start": input.StartsAt = default; break;
            case "end": input.EndsAt = default; break;
            case "both": input.StartsAt = default; input.EndsAt = default; break;
            case "equal": input.EndsAt = input.StartsAt; break;
            case "before": input.EndsAt = input.StartsAt.AddMinutes(-1); break;
        }

        var create = await service.CreateAsync(1, input);
        var update = await service.UpdateAsync(1, saved.Value.Id, input);
        create.IsSuccessful.Should().BeFalse();
        update.IsSuccessful.Should().BeFalse();
        create.Error.Should().BeOfType<ArgumentException>().Which.Message.Should().Be(expectedMessage);
        update.Error.Should().BeOfType<ArgumentException>().Which.Message.Should().Be(expectedMessage);
        db.ChangeTracker.Clear();
        var row = (await db.MovieBroadcastSchedules.ToListAsync()).Should().ContainSingle().Which;
        row.StartsAtUtc.Should().Be(original.StartsAt.UtcDateTime);
        row.EndsAtUtc.Should().Be(original.EndsAt.UtcDateTime);
    }

    /// <summary>放送予定の処理結果と境界条件を検証します。</summary>
    [Fact]
    public async Task 映画が存在しない場合は取得と登録を拒否する()
    {
        using var db = Database();
        (await Service(db).GetUpcomingAsync(999)).Error.Should().BeOfType<KeyNotFoundException>();
        (await Service(db).CreateAsync(999, Input())).Error.Should().BeOfType<KeyNotFoundException>();
    }

    /// <summary>放送予定の処理結果と境界条件を検証します。</summary>
    [Fact]
    public async Task SQLiteでもUTC日時で並べ替えて保存し映画削除時に予定を削除する()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var db = new MovieDbContext(new DbContextOptionsBuilder<MovieDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        await Seed(db);
        var created = await Service(db).CreateAsync(1, Input());
        created.IsSuccessful.Should().BeTrue();
        db.ChangeTracker.Clear();
        (await Service(db).GetUpcomingAsync(1)).Value.Items.Single().StartsAt.Should().Be(Input().StartsAt.ToUniversalTime());
        await db.Movies.Where(m => m.Id == 1).ExecuteDeleteAsync();
        (await db.MovieBroadcastSchedules.CountAsync()).Should().Be(0);
    }
    private static MovieBroadcastImportItemDto ImportItem(long movieId = 1) => new()
    {
        MovieId = movieId, Band = "BS", ChannelName = "映画チャンネル", Audio = "Subtitled",
        StartsAt = Input().StartsAt, EndsAt = Input().EndsAt,
    };

    /// <summary>一括登録では映画IDを使い、タイムゾーンや入力内の重複を正規化します。</summary>
    [Fact]
    public async Task 複数映画を一括登録して再投入と入力内の重複をスキップする()
    {
        using var db = Database();
        await Seed(db);
        var service = Service(db);
        await service.CreateAsync(1, Input());
        var repeated = ImportItem(2);
        repeated.Band = " bs ";
        repeated.ChannelName = " 映画チャンネル ";
        repeated.StartsAt = repeated.StartsAt.ToUniversalTime();
        var input = new MovieBroadcastImportDto { Items = [ImportItem(), ImportItem(2), repeated] };
        var result = await service.ImportAsync(input);
        result.IsSuccessful.Should().BeTrue();
        result.Value.ImportedCount.Should().Be(1);
        result.Value.SkippedCount.Should().Be(2);
        var again = await service.ImportAsync(input);
        again.Value.ImportedCount.Should().Be(0);
        again.Value.SkippedCount.Should().Be(3);
        db.MovieBroadcastSchedules.Should().HaveCount(2);
        var movie2 = (await service.GetForManagementAsync(2)).Value.Single();
        movie2.MovieId.Should().Be(2);
        movie2.StartsAt.Offset.Should().Be(TimeSpan.Zero);
    }

    /// <summary>不正な行や存在しない映画がある場合に、正常な行も含めて保存しないことを検証します。</summary>
    [Theory]
    [InlineData("movie")]
    [InlineData("id")]
    [InlineData("time")]
    [InlineData("null")]
    public async Task 一括登録の不備は全件を保存せずにエラーにする(string invalid)
    {
        using var db = Database();
        await Seed(db);
        var item = ImportItem(2);
        switch (invalid)
        {
            case "movie": item.MovieId = 999; break;
            case "id": item.MovieId = 0; break;
            case "time": item.EndsAt = item.StartsAt; break;
        }
        var input = new MovieBroadcastImportDto { Items = [ImportItem(), invalid == "null" ? null! : item] };
        var result = await Service(db).ImportAsync(input);
        result.IsSuccessful.Should().BeFalse();
        db.MovieBroadcastSchedules.Should().BeEmpty();
    }

    /// <summary>空入力と上限超過をサービスでも拒否します。</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(501)]
    public async Task 一括登録件数を制限する(int count)
    {
        using var db = Database();
        var result = await Service(db).ImportAsync(new MovieBroadcastImportDto { Items = Enumerable.Range(0, count).Select(_ => ImportItem()).ToList() });
        result.Error.Should().BeOfType<ArgumentException>();
    }

    /// <summary>管理一覧には通常表示期間外の予定も含め、別映画の情報を含めません。</summary>
    [Fact]
    public async Task 管理用の取得では過去と30日後以降の予定も返す()
    {
        using var db = Database();
        await Seed(db);
        var service = Service(db);
        var future = Input();
        future.StartsAt = Now.AddDays(60);
        future.EndsAt = future.StartsAt.AddHours(2);
        await service.CreateAsync(1, future);
        var past = Input();
        past.StartsAt = Now.AddDays(-60);
        past.EndsAt = past.StartsAt.AddHours(2);
        await service.CreateAsync(1, past);
        await service.CreateAsync(2, Input());
        (await service.GetUpcomingAsync(1)).Value.Items.Should().BeEmpty();
        var all = await service.GetForManagementAsync(1);
        all.Value.Should().HaveCount(2).And.OnlyContain(i => i.MovieId == 1);
        all.Value.Select(i => i.StartsAt).Should().BeInAscendingOrder();
        (await service.GetForManagementAsync(999)).Error.Should().BeOfType<KeyNotFoundException>();
    }

    /// <summary>一括保存のクエリと重複検出がリレーショナルDBでも動作します。</summary>
    [Fact]
    public async Task SQLiteで一括登録と重複スキップを実行できる()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        using var db = new MovieDbContext(new DbContextOptionsBuilder<MovieDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        await Seed(db);
        var input = new MovieBroadcastImportDto { Items = [ImportItem(), ImportItem(2)] };
        var service = Service(db);
        (await service.ImportAsync(input)).Value.ImportedCount.Should().Be(2);
        db.ChangeTracker.Clear();
        (await service.ImportAsync(input)).Value.SkippedCount.Should().Be(2);
        (await db.MovieBroadcastSchedules.CountAsync()).Should().Be(2);
    }
}

