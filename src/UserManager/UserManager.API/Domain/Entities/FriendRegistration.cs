namespace UserManager.API.Domain.Entities;

/// <summary>フレンド登録用に本人がアプリ外で交換するコード。</summary>
public sealed class FriendCode
{
    /// <summary>発行先の利用者。</summary>
    public Guid UserId { get; init; }

    /// <summary>現在有効なコード。</summary>
    public required string Code { get; set; }
}

/// <summary>一方向の登録。逆向きの登録もある場合だけフレンドとして扱う。</summary>
public sealed class FriendRegistration
{
    /// <summary>登録した本人。</summary>
    public Guid UserId { get; init; }

    /// <summary>コードの所有者。</summary>
    public Guid FriendId { get; init; }
}
