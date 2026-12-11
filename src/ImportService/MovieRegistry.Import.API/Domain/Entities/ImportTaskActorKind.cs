namespace MovieRegistry.Import.API.Domain.Entities;

/// <summary>インポート依頼者として確認できた主体の種別。</summary>
public enum ImportTaskActorKind
{
    /// <summary>依頼者を確認できていない旧タスク。</summary>
    Unknown,

    /// <summary>人間の依頼者。</summary>
    Human,

    /// <summary>人間のユーザー ID を持たないサービス。</summary>
    Service
}
