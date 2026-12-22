using System.Text.Json.Serialization;

namespace MovieCollector.Shared.Authorization;

/// <summary>サービス間の最新権限照会で共有する経路、制限、固定値。</summary>
public static class AuthorizationCheckContract
{
    /// <summary>内部照会の共通経路。</summary>
    public const string Route = "/internal/v1/authorization";
    /// <summary>文書対応状況の照会経路の末尾。</summary>
    public const string CheckDocumentsPath = "check-documents";
    /// <summary>照会本文の最大バイト数。</summary>
    public const int MaximumBodyBytes = 16 * 1024;
    /// <summary>Firebase 数値クレームとして正確に表現可能な最大バージョン。</summary>
    public const long MaximumVersion = 9_007_199_254_740_991;
    /// <summary>共有カタログの更新を照会する。</summary>
    public const string CatalogWrite = "catalog.write";
    /// <summary>個人データの一括更新を照会する。</summary>
    public const string PersonalBulk = "personal.bulk";
    /// <summary>インポートの受付を照会する。</summary>
    public const string ImportSubmit = "import.submit";
    /// <summary>保存済みインポートタスクの実行を照会する。</summary>
    public const string ImportExecute = "import.execute";
    /// <summary>最新権限の照合に成功した。</summary>
    public const string Allowed = "allowed";
    /// <summary>必要な権限または現在の紐付け・バージョンがない。</summary>
    public const string Denied = "denied";
    /// <summary>転送された Firebase ID トークンが無効または失効済み。</summary>
    public const string InvalidUserToken = "invalid_user_token";
    /// <summary>最新権限の照会ができなかった。</summary>
    public const string Unavailable = "authorization_unavailable";
    /// <summary>施行済みの文書に対する操作が必要。</summary>
    public const string DocumentActionRequired = "document_action_required";
    /// <summary>文書対応状況を確認できなかった。</summary>
    public const string DocumentsUnavailable = "documents_unavailable";
}

/// <summary>元の Firebase ID トークンで本人の文書対応状況を照会する。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class DocumentAuthorizationCheckRequest
{
    /// <summary>元の Firebase ID トークン。</summary>
    public required string UserToken { get; init; }
}

/// <summary>文書対応状況の判定結果。</summary>
/// <param name="Allowed">今回の照会で許可されたか。</param>
/// <param name="Reason">固定の理由コード。</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DocumentAuthorizationCheckDecision(
    [property: JsonRequired] bool Allowed,
    [property: JsonRequired] string Reason);

/// <summary>対話中のユーザーの最新権限照会。個人識別子は検証済みトークンから導出する。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class AuthorizationCheckRequest
{
    /// <summary>元の Firebase ID トークン。</summary>
    public required string UserToken { get; init; }
    /// <summary>照会する固定操作。</summary>
    public required string Action { get; init; }
}

/// <summary>Register が保存済みの人間タスクから構築する実行時照会。</summary>
/// <param name="TaskId">Register のタスク ID。</param>
/// <param name="ActorId">受付時に確認した内部ユーザー ID。</param>
/// <param name="Version">受付時に確認した権限バージョン。</param>
/// <param name="Action">インポート実行の固定操作。</param>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TaskAuthorizationCheckRequest(Guid TaskId, Guid ActorId, long Version, string Action);

/// <summary>再利用不可の照会結果。</summary>
/// <remarks>対話中の照会では、文書対応が必要な場合に <c>document_action_required</c> を返す。</remarks>
/// <param name="Allowed">今回の照会で許可されたか。</param>
/// <param name="Reason">固定の理由コード。</param>
/// <param name="CurrentVersion">許可時に照合したバージョン。</param>
/// <param name="DecisionId">照会単位の監査 ID。</param>
[method: JsonConstructor]
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record AuthorizationCheckDecision(
    [property: JsonRequired] bool Allowed,
    [property: JsonRequired] string Reason,
    [property: JsonRequired] long? CurrentVersion,
    [property: JsonRequired] Guid DecisionId);
