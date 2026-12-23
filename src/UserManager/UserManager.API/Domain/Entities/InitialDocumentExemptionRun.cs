namespace UserManager.API.Domain.Entities;

/// <summary>初版免除対象を確定した一度限りの実行記録。</summary>
internal sealed class InitialDocumentExemptionRun
{
    /// <summary>実行記録の固定キー。</summary>
    public int Id { get; init; } = 1;

    /// <summary>対象を固定した DB 時刻（UTC）。</summary>
    public DateTime CapturedAt { get; init; }

    /// <summary>対象となったユーザー数。</summary>
    public int UserCount { get; init; }

    /// <summary>利用規約の初版免除数。</summary>
    public int TermsCount { get; init; }

    /// <summary>プライバシーポリシーの初版免除数。</summary>
    public int PrivacyCount { get; init; }
}
