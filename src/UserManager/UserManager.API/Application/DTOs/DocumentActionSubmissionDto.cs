namespace UserManager.API.Application.DTOs;

/// <summary>本人が選択した文書の版、操作種別、確認の有無。</summary>
public sealed record DocumentActionSubmissionDto(string? Kind, int Version, string? Action, bool Confirmed);

/// <summary>登録済み本人が一括送信する文書操作。</summary>
public sealed record DocumentActionsRequestDto(IReadOnlyList<DocumentActionSubmissionDto?>? Actions);

/// <summary>確定した文書操作と初回記録日時（UTC）。</summary>
public sealed record RecordedDocumentActionDto(string Kind, int Version, string Action, DateTime ActedAt);

/// <summary>登録済み本人の確定済み文書操作の一覧。</summary>
public sealed record DocumentActionsResponseDto(IReadOnlyList<RecordedDocumentActionDto> Actions);
