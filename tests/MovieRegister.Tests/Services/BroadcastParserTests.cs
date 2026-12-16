using System.ComponentModel.DataAnnotations;
using MovieRegistry.Import.API.Application.Parsers;

namespace MovieRegister.Tests.Services;

/// <summary>放送予定のファイル変換を検証する。</summary>
public class BroadcastParserTests
{
    /// <summary>出力先にコピーされたテストファイルを読み込む。</summary>
    private static string Read(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "TestData", "BroadcastImports", name));

    /// <summary>引用符、日本時間とタイムゾーン付きの日時を解釈する。</summary>
    [Fact]
    public void ConvertsCsv()
    {
        var parsed = new BroadcastCsvParser().Parse(Read("quoted-title.csv"));
        Assert.Empty(parsed.Errors);
        var item = Assert.Single(parsed.Items);
        Assert.Equal(550, item.TmdbId);
        Assert.False(item.IsFree);
        Assert.Equal("映画,作品", item.Title);
        Assert.Equal(0, item.StartsAt.Hour);
        Assert.Equal(2, item.EndsAt.Hour);
    }

    /// <summary>前後の空白と放送種別の表記を正規化し、登録先のモデル検証を通す。</summary>
    [Theory]
    [InlineData("padded-schedule.json")]
    [InlineData("padded-schedule.csv")]
    public void NormalizesScheduleBeforeRegistration(string fileName)
    {
        IBroadcastImportParser parser = fileName.EndsWith(".json", StringComparison.Ordinal)
            ? new BroadcastJsonParser() : new BroadcastCsvParser();
        var result = parser.Parse(Read(fileName));
        Assert.Empty(result.Errors);
        var item = Assert.Single(result.Items);
        Validator.ValidateObject(item, new ValidationContext(item), validateAllProperties: true);
        Assert.Equal("CS", item.Band);
        Assert.Equal("映画局", item.ChannelName);
        Assert.Equal("100ch", item.ChannelNumber);
        Assert.Equal("HD", item.Quality);
        Assert.Equal("https://example.com/movie", item.ProgramUrl);
    }

    /// <summary>件数上限を検証する。</summary>
    [Fact]
    public void EnforcesLimit()
    {
        var parser = new BroadcastCsvParser();
        var result = parser.Parse(Read("schedules-500.csv"));
        Assert.Empty(result.Errors);
        Assert.Equal(500, result.Items.Count);
        var overLimit = Read("schedules-501.csv");
        Assert.Throws<ArgumentException>(() => parser.Parse(overLimit));
    }

    /// <summary>不正な値と列数の行位置を保持する。</summary>
    [Fact]
    public void ReportsInvalidFields()
    {
        var parsed = new BroadcastCsvParser().Parse(Read("invalid.csv"));
        Assert.Equal("tmdbId", parsed.Errors[0].Field);
        Assert.Equal(2, parsed.Errors[0].LineNumber);
        Assert.Equal(3, parsed.Errors[1].LineNumber);
    }

    /// <summary>JSON はタイムゾーンを必須とする。</summary>
    [Fact]
    public void RequiresExplicitJsonOffset()
    {
        var parser = new BroadcastJsonParser();
        Assert.Single(parser.Parse(Read("utc.json")).Items);
        Assert.Equal("startsAt", Assert.Single(parser.Parse(Read("missing-offset.json")).Errors).Field);
    }

    /// <summary>放送日時の不正を検出する。</summary>
    [Theory]
    [InlineData("invalid-date.csv", "startsAt")]
    [InlineData("end-before-start.csv", "endsAt")]
    public void RejectsInvalidDates(string fileName, string field)
    {
        var input = new BroadcastCsvParser().Parse(Read(fileName));
        Assert.Equal(field, Assert.Single(input.Errors).Field);
    }

    /// <summary>重複した列名と不明な列名を拒否する。</summary>
    [Theory]
    [InlineData("duplicate-header.csv")]
    [InlineData("unknown-header.csv")]
    public void RejectsInvalidHeaders(string fileName)
    {
        var input = Read(fileName);
        Assert.Throws<ArgumentException>(() => new BroadcastCsvParser().Parse(input));
    }

    /// <summary>JSON の誤った型、番組 URL、音声、識別子を拒否する。</summary>
    [Theory]
    [InlineData("invalid-tmdbId.json", "tmdbId")]
    [InlineData("invalid-movieId.json", "movieId")]
    [InlineData("invalid-audio.json", "audio")]
    [InlineData("invalid-programUrl.json", "programUrl")]
    public void ReportsJsonField(string fileName, string field)
    {
        var result = new BroadcastJsonParser().Parse(Read(fileName));
        Assert.Equal(field, Assert.Single(result.Errors).Field);
    }
}
