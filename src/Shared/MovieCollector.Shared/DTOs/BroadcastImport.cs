using System.ComponentModel.DataAnnotations;
using MovieCollector.Shared.Enums;

namespace MovieCollector.Shared.DTOs;

/// <summary>放送予定の共通入力。</summary>
public class BroadcastScheduleInput
{
    /// <summary>放送種別。</summary>
    [Required, MaxLength(2)]
    public string Band { get; set; } = string.Empty;
    /// <summary>放送局名。</summary>
    [Required, MaxLength(100)]
    public string ChannelName { get; set; } = string.Empty;
    /// <summary>チャンネル番号。</summary>
    [MaxLength(16)]
    public string? ChannelNumber { get; set; }
    /// <summary>放送開始日時。</summary>
    public DateTimeOffset StartsAt { get; set; }
    /// <summary>放送終了日時。</summary>
    public DateTimeOffset EndsAt { get; set; }
    /// <summary>音声・字幕の種別。</summary>
    [Required, MaxLength(16)]
    public string Audio { get; set; } = "Unknown";
    /// <summary>無料放送かどうか。</summary>
    public bool? IsFree { get; set; }
    /// <summary>画質。</summary>
    [MaxLength(20)]
    public string? Quality { get; set; }
    /// <summary>番組ページの URL。</summary>
    [MaxLength(2048)]
    public string? ProgramUrl { get; set; }

    /// <summary>共通の入力検証エラーを返す。</summary>
    public string? ValidateSchedule() => ValidateSchedule(out _);

    /// <summary>検証エラーと入力項目名を返す。</summary>
    public string? ValidateSchedule(out string field)
    {
        field = "band";
        if (Band?.Trim().ToUpperInvariant() is not ("BS" or "CS")) return "放送種別はBSまたはCSを指定してください。";
        field = "channelName";
        if (string.IsNullOrWhiteSpace(ChannelName) || ChannelName.Trim().Length > 100) return "チャンネル名は1〜100文字で入力してください。";
        field = "startsAt";
        if (StartsAt == default) return "開始日時を指定してください。";
        field = "endsAt";
        if (EndsAt == default) return "終了日時を指定してください。";
        if (EndsAt <= StartsAt) return "終了日時は開始日時より後にしてください。";
        field = "audio";
        if (Audio is not ("Unknown" or "Subtitled" or "Dubbed" or "Original")) return "音声・字幕の種別が不正です。";
        field = ChannelNumber?.Trim().Length > 16 ? "channelNumber" : "quality";
        if (ChannelNumber?.Trim().Length > 16 || Quality?.Trim().Length > 20) return "チャンネル番号または画質の文字数が上限を超えています。";
        var url = ProgramUrl?.Trim();
        field = "programUrl";
        if (!string.IsNullOrEmpty(url) && (url.Length > 2048 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || !string.IsNullOrEmpty(uri.UserInfo)))
            return "番組ページは認証情報を含まないHTTPまたはHTTPSのURLを入力してください。";
        return null;
    }
}

/// <summary>一括登録する放送予定と映画の指定。</summary>
public sealed class BroadcastImportItem : BroadcastScheduleInput
{
    /// <summary>カタログの映画 ID。</summary>
    public long? MovieId { get; init; }
    /// <summary>入力の TMDB 映画 ID。</summary>
    public long? TmdbId { get; init; }
    /// <summary>作品名。</summary>
    public string? Title { get; init; }
    /// <summary>製作年。</summary>
    public int? ProductionYear { get; init; }

    /// <summary>映画指定と放送予定を検証する。</summary>
    public string? ValidateItem() => ValidateItem(out _);

    /// <summary>検証エラーと入力項目名を返す。</summary>
    public string? ValidateItem(out string field)
    {
        field = TmdbId.HasValue ? "tmdbId" : "movieId";
        if (MovieId is <= 0 || TmdbId is <= 0 || (MovieId.HasValue && TmdbId.HasValue))
            return "movieId または tmdbId のどちらか一方を正の整数で指定してください。";
        field = "title";
        if (!MovieId.HasValue && !TmdbId.HasValue && string.IsNullOrWhiteSpace(Title))
            return "映画 ID または作品名（title）を指定してください。";
        field = Title?.Length > 256 ? "title" : "productionYear";
        if (Title?.Length > 256 || ProductionYear is < 1 or > 9999) return "作品名または製作年が不正です。";
        return ValidateSchedule(out field);
    }
}

/// <summary>カタログ内の映画の照合結果。</summary>
/// <param name="MovieId">一意に対応する映画の ID。</param>
/// <param name="Title">登録済みの作品名。</param>
/// <param name="Ambiguous">複数の映画に対応するかどうか。</param>
public sealed record BroadcastMovieMatch(long? MovieId, string? Title, bool Ambiguous = false);

/// <summary>新規登録する映画の基本情報。</summary>
/// <param name="Title">作品名。</param>
/// <param name="OriginalTitle">原題。</param>
/// <param name="ReleasedDate">公開日。</param>
/// <param name="Runtime">上映時間。</param>
/// <param name="Overview">概要。</param>
/// <param name="ProductionYear">JSON に記載された製作年。</param>
/// <param name="TmdbId">照合済みの TMDB 映画 ID。</param>
public sealed record BroadcastMovieDraft(string Title, string OriginalTitle, DateOnly? ReleasedDate,
    int? Runtime, string Overview, int? ProductionYear, long? TmdbId);

/// <summary>放送予定の照合結果と登録候補。</summary>
/// <param name="Input">入力の放送予定。</param>
/// <param name="Match">既存の映画との照合結果。</param>
/// <param name="Movie">新規登録候補。</param>
/// <param name="Reason">行を登録できなかった理由。</param>
/// <param name="Failed">照合に失敗したかどうか。</param>
public sealed record BroadcastImportPlanRow(BroadcastImportItem Input, BroadcastMovieMatch? Match,
    BroadcastMovieDraft? Movie, string? Reason = null, bool Failed = false);

/// <summary>放送予定の行別結果。</summary>
/// <param name="LineNumber">入力配列の行番号。</param>
/// <param name="Input">取り込み対象の放送予定。</param>
/// <param name="Title">作品名。</param>
/// <param name="Status">放送予定の処理結果。</param>
/// <param name="Reason">スキップまたは失敗の理由。</param>
/// <param name="MovieSource">この行で新規登録した映画の情報源。</param>
public sealed record BroadcastImportRowResult(int LineNumber, BroadcastImportItem Input, string? Title,
    RegisterStatus Status, string? Reason, string? MovieSource = null);

/// <summary>1つのジョブで登録した放送予定と映画の結果。</summary>
/// <param name="Rows">放送予定の行別結果。</param>
/// <param name="Movies">新規登録した映画。</param>
public sealed record BroadcastImportOutcome(IReadOnlyList<BroadcastImportRowResult> Rows, IReadOnlyList<ImportItemResultDto> Movies);

/// <summary>放送予定の登録履歴に表示する受付情報。</summary>
/// <param name="Source">ファイル名または貼り付け入力。</param>
/// <param name="InputCount">放送予定の入力件数。</param>
/// <param name="RegisterMissingMovies">未登録映画を追加するかどうか。</param>
/// <param name="RegisterWithoutTmdb">TMDB 未掲載の映画を入力情報で登録するかどうか。</param>
public sealed record BroadcastImportReceipt(string Source, int InputCount, bool RegisterMissingMovies, bool RegisterWithoutTmdb);
