namespace UserManager.API.Application.Interfaces;

/// <summary>明示的に承認された外部 ID の対応を保持する。</summary>
public interface IUserIdentityRepository
{
    /// <summary>発行者と UID が一致する有効な紐付けだけを取得する。</summary>
    Task<UserIdentity?> GetActiveFirebaseAsync(string issuer, string uid, CancellationToken ct = default);

    /// <summary>内部ユーザーに現在紐付いている Firebase identity を取得する。</summary>
    Task<UserIdentity?> GetActiveForUserAsync(Guid userId, CancellationToken ct = default);

    /// <summary>紐付けを保存する。重複・競合は DB の制約違反として呼出元へ返す。</summary>
    Task AddAsync(UserIdentity identity, CancellationToken ct = default);
}
