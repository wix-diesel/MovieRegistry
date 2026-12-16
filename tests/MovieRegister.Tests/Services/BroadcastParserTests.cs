using MovieRegistry.Import.API.Application.Parsers;

namespace MovieRegister.Tests.Services;

/// <summary>放送予定のファイル変換を検証する。</summary>
public class BroadcastParserTests
{
    private const string Header = "tmdbId,title,band,channelName,startsAt,endsAt,isFree";
    private const string Row = "550,\"映画,作品\",BS,局,2026/12/1 9:00,2026-12-01T02:00:00Z,FALSE";

    /// <summary>引用符、日本時間とタイムゾーン付きの日時を解釈する。</summary>
    [Fact]
    public void ConvertsCsv()
    {
        var parsed = new BroadcastCsvParser().Parse(Header + "\r\n" + Row);
        Assert.Empty(parsed.Errors);
        var item = Assert.Single(parsed.Items);
        Assert.Equal(550, item.TmdbId);
        Assert.False(item.IsFree);
        Assert.Equal("映画,作品", item.Title);
        Assert.Equal(0, item.StartsAt.Hour);
        Assert.Equal(2, item.EndsAt.Hour);
    }

    /// <summary>件数上限を検証する。</summary>
    [Fact]
    public void EnforcesLimit()
    {
        var text = Header + "\n" + string.Join("\n", Enumerable.Repeat(Row, 500));
        var parser = new BroadcastCsvParser();
        Assert.Equal(500, parser.Parse(text).Items.Count);
        Assert.Throws<ArgumentException>(() => parser.Parse(text + "\n" + Row));
    }

    /// <summary>不正な値と列数の行位置を保持する。</summary>
    [Fact]
    public void ReportsInvalidFields()
    {
        var parsed = new BroadcastCsvParser().Parse(Header + "\n" + Row.Replace("550", "a") + "\n1,2");
        Assert.Equal("tmdbId", parsed.Errors[0].Field);
        Assert.Equal(2, parsed.Errors[0].LineNumber);
        Assert.Equal(3, parsed.Errors[1].LineNumber);
    }

    /// <summary>JSON はタイムゾーンを必須とする。</summary>
    [Fact]
    public void RequiresExplicitJsonOffset()
    {
        const string json = """{"items":[{"movieId":1,"band":"CS","channelName":"局","startsAt":"2026-01-01T00:00Z","endsAt":"2026-01-01T01:00Z"}]}""";
        var parser = new BroadcastJsonParser();
        Assert.Single(parser.Parse(json).Items);
        Assert.NotEmpty(parser.Parse(json.Replace("Z", "")).Errors);
    }

    /// <summary>放送時間と列の不正を検出する。</summary>
    [Theory]
    [InlineData("2026-02-30 09:00", "startsAt")]
    [InlineData("2026-12-01T03:00:00Z", "endsAt")]
    public void RejectsInvalidDates(string start, string field)
    {
        var input = new BroadcastCsvParser().Parse(Header + "\n" + Row.Replace("2026/12/1 9:00", start));
        Assert.Equal(field, Assert.Single(input.Errors).Field);
    }

    /// <summary>重複した列名と不明な列名を拒否する。</summary>
    [Theory]
    [InlineData("title,作品名")]
    [InlineData("tmdbID,band")]
    public void RejectsInvalidHeaders(string header)
    {
        Assert.Throws<ArgumentException>(() => new BroadcastCsvParser().Parse(header + "\n1,2"));
    }

    /// <summary>JSON の誤った型、番組 URL、音声、識別子を拒否する。</summary>
    [Theory]
    [InlineData("\"tmdbId\":\"1\"", "tmdbId")]
    [InlineData("\"movieId\":0", "movieId")]
    [InlineData("\"audio\":\"invalid\"", "audio")]
    [InlineData("\"programUrl\":\"https://user@example.com/\"", "programUrl")]
    public void ReportsJsonField(string extra, string field)
    {
        var data = $$"""{"items":[{"title":"映画","band":"BS","channelName":"局","startsAt":"2026-01-01T00:00Z","endsAt":"2026-01-01T01:00Z",{{extra}}}]}""";
        Assert.Equal(field, Assert.Single(new BroadcastJsonParser().Parse(data).Errors).Field);
    }
}
