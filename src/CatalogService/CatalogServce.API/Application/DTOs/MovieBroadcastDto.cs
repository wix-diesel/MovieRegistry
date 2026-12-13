using System.ComponentModel.DataAnnotations;

namespace MovieRegistry.Catalog.API.Application.DTOs;

/// <summary>映画の放送予定の登録・更新入力です。</summary>
public class MovieBroadcastWriteDto
{
    /// <summary>放送種別（BSまたはCS）。</summary>
    [Required, MaxLength(2)]
    public string Band { get; set; } = string.Empty;
    /// <summary>チャンネル名。</summary>
    [Required, MaxLength(100)]
    public string ChannelName { get; set; } = string.Empty;
    /// <summary>チャンネル番号。</summary>
    [MaxLength(16)]
    public string? ChannelNumber { get; set; }
    /// <summary>タイムゾーンを含む放送開始日時。</summary>
    public DateTimeOffset StartsAt { get; set; }
    /// <summary>タイムゾーンを含む放送終了日時。</summary>
    public DateTimeOffset EndsAt { get; set; }
    /// <summary>Subtitled、Dubbed、Original、Unknownのいずれか。</summary>
    [Required, MaxLength(16)]
    public string Audio { get; set; } = "Unknown";
    /// <summary>無料かどうか。未確認の場合はnull。</summary>
    public bool? IsFree { get; set; }
    /// <summary>画質。</summary>
    [MaxLength(20)]
    public string? Quality { get; set; }
    /// <summary>HTTPまたはHTTPSの番組ページURL。</summary>
    [MaxLength(2048)]
    public string? ProgramUrl { get; set; }
}

/// <summary>保存された放送予定です。</summary>
public class MovieBroadcastDto : MovieBroadcastWriteDto
{
    /// <summary>放送予定の識別子。</summary>
    public long Id { get; set; }
    /// <summary>対象の映画ID。</summary>
    public long MovieId { get; set; }
    /// <summary>最終更新日時。</summary>
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>今後30日間と放送中の番組を含む放送予定一覧です。</summary>
public class MovieBroadcastListDto
{
    /// <summary>開始日時順の放送予定。</summary>
    public List<MovieBroadcastDto> Items { get; set; } = [];
    /// <summary>取得の基準日時。</summary>
    public DateTimeOffset From { get; set; }
    /// <summary>検索対象の終了日時。この日時に開始する番組は含みません。</summary>
    public DateTimeOffset Until { get; set; }
}

/// <summary>映画IDを指定した放送予定の一括登録入力です。</summary>
public class MovieBroadcastImportItemDto : MovieBroadcastWriteDto
{
    /// <summary>MovieRegistry内の映画ID。</summary>
    [Range(1, long.MaxValue)]
    public long? MovieId { get; set; }
    /// <summary>TMDBの映画ID。</summary>
    [Range(1, long.MaxValue)]
    public long? TmdbId { get; set; }
}

/// <summary>最大500件の放送予定をまとめて登録します。</summary>
public class MovieBroadcastImportDto
{
    /// <summary>映画IDと放送予定の一覧。</summary>
    [Required, MinLength(1), MaxLength(500)]
    public List<MovieBroadcastImportItemDto> Items { get; set; } = [];
}

/// <summary>放送予定の一括登録結果です。</summary>
public class MovieBroadcastImportResultDto
{
    /// <summary>新規登録した件数。</summary>
    public int ImportedCount { get; set; }
    /// <summary>登録済み、または入力内で重複したためスキップした件数。</summary>
    public int SkippedCount { get; set; }
}

