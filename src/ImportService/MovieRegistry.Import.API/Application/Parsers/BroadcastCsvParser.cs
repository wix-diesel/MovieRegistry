using System.Globalization;
using CsvHelper;

using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Import.API.Application.Parsers;

/// <summary>放送予定 CSV の列名、型、日本時間を共通入力に変換する。</summary>
internal sealed class BroadcastCsvParser : IBroadcastImportParser
{
    private static readonly HashSet<string> Columns =
    [
        "movieId", "tmdbId", "title", "productionYear", "band", "channelName", "channelNumber",
        "startsAt", "endsAt", "audio", "isFree", "quality", "programUrl", "TMDB", "備考"
    ];

    /// <inheritdoc/>
    public BroadcastInput Parse(string text)
    {
        var result = new BroadcastInput();
        using var csv = CsvReader.Create(new StringReader(text), new CsvReaderOptions
        {
            HasHeader = true, Separator = ',', TrackLineNumbers = true,
            MalformedData = CsvMalformedDataHandling.Throw, MissingField = CsvMissingFieldHandling.Throw
        });
        try
        {
            csv.ReadHeader();
            var columns = new Dictionary<string, int>();
            for (var i = 0; i < csv.Headers.Count(); i++)
            {
                var name = csv.Headers[i].Trim() switch
                {
                    "作品名" => "title", "チャンネル" => "channelName",
                    "開始日時（日本時間）" => "startsAt", "終了日時（日本時間）" => "endsAt",
                    var other => other ?? ""
                };
                if (!Columns.Contains(name) || !columns.TryAdd(name, i))
                    throw new ArgumentException($"CSVの{i + 1}列目の列名が不明または重複しています。");
            }
            var count = 0;
            while (csv.Read())
            {
                if (++count > 500) throw new ArgumentException("CSVは500件以下に分割してください。");
                var line = (int)csv.LineNumber;
                if (csv.FieldCount != columns.Count)
                {
                    result.Errors.Add(new(line, "CSV", "列数がヘッダーと一致しません。"));
                    continue;
                }
                string? Get(string key) => columns.TryGetValue(key, out var index) && !string.IsNullOrWhiteSpace(csv.GetString(index))
                    ? csv.GetString(index).Trim() : null;
                long? Id(string key)
                {
                    if (Get(key) is not { } value) return null;
                    if (long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                        && id > 0 && (key != "productionYear" || id <= 9999)) return id;
                    result.Errors.Add(new(line, key, "正の整数を指定してください。"));
                    return null;
                }
                DateTimeOffset Date(string key)
                {
                    var value = Get(key)?.Replace(' ', 'T').Replace('/', '-');
                    if (DateTime.TryParseExact(value, ["yyyy-M-d'T'H:mm", "yyyy-M-d'T'H:mm:ss.FFFFFFF"],
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
                        && local >= DateTime.MinValue.AddHours(9)) return new DateTimeOffset(local, TimeSpan.FromHours(9));
                    if (value is { Length: >= 17 } && (value.EndsWith('Z') || value[^6] is '+' or '-')
                        && DateTimeOffset.TryParseExact(value, ["yyyy-MM-dd'T'HH:mmK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"],
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var zoned)) return zoned;
                    result.Errors.Add(new(line, key, "日時が不正です。"));
                    return default;
                }
                var channel = Get("channelName") ?? "";
                var number = columns.ContainsKey("band") ? null : channel switch
                {
                    "WOWOWプライム" => "191ch", "WOWOWライブ" => "192ch", "WOWOWシネマ" => "193ch", _ => null
                };
                var before = result.Errors.Count;
                var free = Get("isFree")?.ToLowerInvariant();
                if (free is not (null or "null" or "true" or "false"))
                    result.Errors.Add(new(line, "isFree", "true、false、nullのいずれかを指定してください。"));
                var item = new BroadcastImportItem
                {
                    MovieId = Id("movieId"), TmdbId = Id("tmdbId"), Title = Get("title"),
                    ProductionYear = (int?)Id("productionYear"), Band = Get("band")?.ToUpperInvariant() ?? (number != null ? "BS" : ""),
                    ChannelName = channel, ChannelNumber = Get("channelNumber") ?? number,
                    StartsAt = Date("startsAt"), EndsAt = Date("endsAt"), Audio = Get("audio") ?? "Unknown",
                    IsFree = free is "true" or "false" ? free == "true" : null,
                    Quality = Get("quality"), ProgramUrl = Get("programUrl")
                };
                if (before == result.Errors.Count) result.Add(line, item);
            }
            if (count == 0) throw new ArgumentException("CSVに放送予定を指定してください。");
        }
        catch (CsvFormatException)
        {
            result.Errors.Add(new((int)csv.LineNumber, "CSV", "列数または引用符を確認してください。"));
        }
        return result;
    }
}
