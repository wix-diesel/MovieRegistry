using MovieCollector.Shared.DTOs;
using MovieRegistry.Import.API.Application.DTOs;

namespace MovieRegistry.Import.API.Application.Parsers;

/// <summary>入力形式ごとの放送予定読み取り。</summary>
internal interface IBroadcastImportParser
{
    /// <summary>入力を共通の放送予定と検証結果に変換する。</summary>
    BroadcastInput Parse(string text);
}

/// <summary>解析結果。エラーがある場合は一括登録しない。</summary>
internal sealed class BroadcastInput
{
    /// <summary>変換済みの放送予定。</summary>
    public List<BroadcastImportItem> Items { get; } = [];
    /// <summary>入力エラー。</summary>
    public List<BroadcastInputError> Errors { get; } = [];

    /// <summary>共通ルールをファイルの行位置に対応させる。</summary>
    public void Add(int line, BroadcastImportItem item)
    {
        if (item.ValidateItem(out var field) is { } issue)
        {
            Errors.Add(new(line, field, issue));
            return;
        }
        item.Band = item.Band.Trim().ToUpperInvariant();
        item.ChannelName = item.ChannelName.Trim();
        item.ChannelNumber = item.ChannelNumber?.Trim();
        item.Quality = item.Quality?.Trim();
        item.ProgramUrl = item.ProgramUrl?.Trim();
        item.StartsAt = item.StartsAt.ToUniversalTime();
        item.EndsAt = item.EndsAt.ToUniversalTime();
        Items.Add(item);
    }
}
