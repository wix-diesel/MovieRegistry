using System.Text.Json;
using MovieCollector.Shared.DTOs;

namespace MovieRegistry.Import.API.Application.Parsers;

/// <summary>ファイル中の登録方針は使用せず、items だけを読み取る。</summary>
internal sealed class BroadcastJsonParser : IBroadcastImportParser
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>日時には明示的なタイムゾーンを要求する。</summary>
    private static bool HasZone(JsonElement row, string field)
    {
        if (!row.TryGetProperty(field, out var date) || date.ValueKind != JsonValueKind.String) return false;
        var value = date.GetString()!;
        return value.Length >= 17 && (value.EndsWith('Z') || value[^6] is '+' or '-');
    }

    /// <inheritdoc/>
    public BroadcastInput Parse(string text)
    {
        var result = new BroadcastInput();
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("items", out var items)
                || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() is < 1 or > 500)
                throw new ArgumentException("items に1〜500件の放送予定を指定してください。");

            var line = 0;
            foreach (var row in items.EnumerateArray())
            {
                line++;
                try
                {
                    var item = row.Deserialize<BroadcastImportItem>(Options);
                    if (item is null) throw new JsonException();
                    if (!HasZone(row, "startsAt") || !HasZone(row, "endsAt"))
                    {
                        result.Errors.Add(new(line, !HasZone(row, "startsAt") ? "startsAt" : "endsAt", "タイムゾーン付きの日時を指定してください。"));
                        continue;
                    }
                    result.Add(line, item);
                }
                catch (JsonException ex)
                {
                    result.Errors.Add(new(line, ex.Path?.TrimStart('$', '.') ?? "items", "JSONの項目またはデータ型が不正です。"));
                }
            }
        }
        catch (JsonException ex)
        {
            result.Errors.Add(new((int)(ex.LineNumber ?? 0) + 1, "JSON", "JSONの構文が不正です。"));
        }
        return result;
    }
}
