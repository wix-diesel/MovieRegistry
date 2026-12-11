namespace MovieRegistry.Import.API.Domain.Entities;

/// <summary>認証で確認したインポート依頼者。</summary>
/// <param name="Kind">依頼者の種別。</param>
/// <param name="AppUserId">Firebase で確認した内部ユーザー ID。</param>
/// <param name="ClientId">サービスのクライアント ID。</param>
/// <param name="ClaimsVersion">Firebase で確認した受付時の権限バージョン。</param>
public sealed record ImportTaskRequester(
    ImportTaskActorKind Kind, Guid? AppUserId = null, Guid? ClientId = null,
    long? ClaimsVersion = null);
