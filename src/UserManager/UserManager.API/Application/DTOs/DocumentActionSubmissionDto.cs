namespace UserManager.API.Application.DTOs;

/// <summary>本人が選択した文書の版、操作種別、確認の有無。</summary>
public sealed record DocumentActionSubmissionDto(string? Kind, int Version, string? Action, bool Confirmed);
