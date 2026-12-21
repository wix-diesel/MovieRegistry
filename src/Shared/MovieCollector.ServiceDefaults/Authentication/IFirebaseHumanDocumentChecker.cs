namespace MovieCollector.Shared.Authorization;

/// <summary>文書照会で確定した結果、または判定不能を表す。</summary>
public enum DocumentAuthorizationStatus
{
    /// <summary>文書対応状況を確認できなかった。</summary>
    Unavailable = 0,
    /// <summary>施行済みの文書への追加対応は不要。</summary>
    Allowed,
    /// <summary>施行済みの文書への対応が必要。</summary>
    ActionRequired,
    /// <summary>停止などにより本人の権限がない。</summary>
    Forbidden,
    /// <summary>元の Firebase ID トークンは無効または失効済み。</summary>
    InvalidUserToken
}

/// <summary>元の Firebase ID トークンで本人の文書対応状況を照会する。</summary>
public interface IFirebaseHumanDocumentChecker
{
    /// <summary>その時点で有効な文書への対応要否を返す。</summary>
    Task<DocumentAuthorizationStatus> CheckDocumentsAsync(string userToken, CancellationToken ct = default);
}
