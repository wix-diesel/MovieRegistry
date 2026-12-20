namespace UserManager.API.Application.DTOs;

/// <summary>同じ DB 時刻で判定した本人の文書対応状況。</summary>
public sealed record UserDocumentStatusDto(DateTime ServerTime, DateTime? NextEffectiveAt,
    IReadOnlyList<RequiredDocumentActionDto> RequiredActions, IReadOnlyList<UserDocumentDto> Documents);

/// <summary>現行版に対して必要な操作。</summary>
public sealed record RequiredDocumentActionDto(string Kind, int Version, string Action);

/// <summary>種別ごとの対応要否、現行版、最後の操作、初版免除、未対応期間の変更点。</summary>
public sealed record UserDocumentDto(string Kind, string Status, int CurrentVersion,
    LastDocumentActionDto? LastAction, int? InitialExemptionVersion, IReadOnlyList<DocumentChangeDto> Changes);

/// <summary>本人が最後に実行した操作とその UTC 日時。</summary>
public sealed record LastDocumentActionDto(int Version, string Action, DateTime ActedAt);

/// <summary>施行済みの版ごとの変更点。</summary>
public sealed record DocumentChangeDto(int Version, string Changes);
