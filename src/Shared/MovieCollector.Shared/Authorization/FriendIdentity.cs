namespace MovieCollector.Shared.Authorization;

/// <summary>相互登録が有効なフレンドの表示用情報。</summary>
/// <param name="UserId">内部ユーザーID。</param>
/// <param name="DisplayName">公開用の別名。</param>
public sealed record FriendIdentity(Guid UserId, string DisplayName);
