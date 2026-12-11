namespace UserManager.API.Application.Interfaces;

/// <summary>初回申請時に確保する、サーバーで確認済みの本人確認情報。</summary>
/// <param name="Issuer">Firebase 発行者。</param>
/// <param name="FirebaseUid">申請 UID。</param>
/// <param name="Provider">OAuth プロバイダー。</param>
/// <param name="ProviderSubject">プロバイダー側の識別子。</param>
/// <param name="ChallengeHash">確認チャレンジの SHA-256 ハッシュ。</param>
/// <param name="Now">判定日時（UTC）。</param>
/// <param name="VerificationExpiresAt">本人確認の期限（UTC）。</param>
public sealed record InvitationClaim(string Issuer, string FirebaseUid, string Provider,
    string ProviderSubject, byte[] ChallengeHash, DateTime Now, DateTime VerificationExpiresAt)
{
    /// <summary>申請時の表示名。</summary>
    public string? UserName { get; init; }
    /// <summary>プロバイダー由来のメールと招待先の一致有無。</summary>
    public bool? EmailMatches { get; init; }
}

/// <summary>招待の追跡読取り・追加予約・初回申請の条件付き更新。</summary>
public interface IUserInvitationRepository
{
    /// <summary>招待を追跡付きで取得する。</summary>
    Task<UserInvitation?> GetAsync(Guid id, CancellationToken ct = default);
    /// <summary>トークンのハッシュで招待を追跡付きで取得する。</summary>
    Task<UserInvitation?> GetByTokenHashAsync(byte[] tokenHash, CancellationToken ct = default);
    /// <summary>追加を予約する。確定は業務トランザクション境界で行う。</summary>
    void Add(UserInvitation invitation);
    /// <summary>未申請・有効な招待だけを直ちに条件付き更新する。同 UID の再送は呼出し側で状態を再取得する。</summary>
    Task<bool> TryClaimAsync(Guid id, byte[] expectedRowVersion, InvitationClaim claim, CancellationToken ct = default);
}
