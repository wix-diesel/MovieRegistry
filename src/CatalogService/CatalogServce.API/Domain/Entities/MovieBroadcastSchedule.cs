namespace MovieRegistry.Catalog.API.Domain.Entities;

/// <summary>映画のBS・CS放送予定です。日時はUTCで保持します。</summary>
public class MovieBroadcastSchedule
{
    /// <summary>放送予定の識別子。</summary>
    public long Id { get; set; }
    /// <summary>対象の映画ID。</summary>
    public long MovieId { get; set; }
    /// <summary>対象の映画。</summary>
    public Movie Movie { get; set; } = null!;
    /// <summary>放送種別（BSまたはCS）。</summary>
    public string Band { get; set; } = string.Empty;
    /// <summary>チャンネル名。</summary>
    public string ChannelName { get; set; } = string.Empty;
    /// <summary>チャンネル番号。未指定の場合はnull。</summary>
    public string? ChannelNumber { get; set; }
    /// <summary>放送開始日時（UTC）。</summary>
    public DateTime StartsAtUtc { get; set; }
    /// <summary>放送終了日時（UTC）。</summary>
    public DateTime EndsAtUtc { get; set; }
    /// <summary>音声・字幕の種別。</summary>
    public string Audio { get; set; } = "Unknown";
    /// <summary>無料放送かどうか。未確認の場合はnull。</summary>
    public bool? IsFree { get; set; }
    /// <summary>画質。未指定の場合はnull。</summary>
    public string? Quality { get; set; }
    /// <summary>放送局の番組ページURL。</summary>
    public string? ProgramUrl { get; set; }
    /// <summary>最終更新日時（UTC）。</summary>
    public DateTime UpdatedAtUtc { get; set; }
}
