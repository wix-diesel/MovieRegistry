namespace UserManager.API.Application.DTOs;

/// <summary>Firebaseの管理操作から取得したユーザー状態。ログへ出力しない。</summary>
public sealed class FirebaseUserSnapshot
{
    /// <summary>Firebase UID。</summary>
    public required string Uid { get; init; }
    /// <summary>Firebase側の利用停止状態。</summary>
    public bool Disabled { get; init; }
    /// <summary>登録メールアドレス。本人確認や内部ユーザー統合の根拠にはしない。</summary>
    public string? Email { get; init; }
    /// <summary>Firebaseが保持するメール検証状態。</summary>
    public bool EmailVerified { get; init; }
    /// <summary>現在のCustom Claims。</summary>
    public required IReadOnlyDictionary<string, object> CustomClaims { get; init; }
    /// <summary>この時刻より前に認証されたセッションの失効境界。</summary>
    public DateTimeOffset TokensValidAfter { get; init; }
}

/// <summary>停止・失効検証を通過した本人情報。生トークンは保持しない。</summary>
public sealed class FirebaseVerifiedIdentity
{
    /// <summary>Admin SDK が取得した連携プロバイダー情報。</summary>
    public IReadOnlyList<FirebaseLinkedProvider> Providers { get; init; } = [];

    /// <summary>Firebase が保持するメール検証状態。</summary>
    public bool EmailVerified { get; init; }

    /// <summary>Firebase による直近の認証時刻。</summary>
    public DateTimeOffset AuthenticatedAt { get; init; }

    /// <summary>新規登録に使用できる検証済みメールアドレス。</summary>
    public string? Email { get; init; }

    /// <summary>検証済みFirebase UID。</summary>
    public required string Uid { get; init; }
}

/// <summary>Firebase が保持する OAuth 連携情報。</summary>
/// <param name="Provider">プロバイダー ID。</param>
/// <param name="Subject">プロバイダー内の識別子。</param>
/// <param name="Email">プロバイダー由来のメール。</param>
public sealed record FirebaseLinkedProvider(string Provider, string Subject, string? Email);
