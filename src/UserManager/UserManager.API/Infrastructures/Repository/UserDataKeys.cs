using System.Security.Cryptography;
using System.Text.Json;

namespace UserManager.API.Infrastructures.Repository;

internal static class UserDataKeys
{
    internal const string Guard = "guard:state";
    internal static string User(Guid id) => $"user:{id:D}";
    internal static string Invite(Guid id) => $"invite:{id:D}";
    internal static string Claims(Guid id) => $"claims:{id:D}";
    internal static string Code(Guid id) => $"friend-code:{id:D}";
    internal static string Friend(Guid id, Guid target) => $"friend:{id:D}:{target:D}";
    internal static string Document(string kind, int version) => $"doc:{kind}:{version}";
    internal static string Exemption(Guid id, string kind) => $"exemption:{id:D}:{kind}";
    internal static string Hash(params string[] parts) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(parts)));
    internal static string NormalizeEmail(string email) => email.Trim(' ').ToUpperInvariant();

    internal static string TypeOf(Type type) => type.Name switch
    {
        nameof(Domain.Entities.User) => "user",
        nameof(UserIdentity) => "identity",
        nameof(UserInvitation) => "invite",
        nameof(ClaimsSyncState) => "claims",
        nameof(UserAuditLog) => "audit",
        nameof(FriendCode) => "friend-code",
        nameof(FriendRegistration) => "friend",
        nameof(DocumentVersion) => "doc",
        nameof(DocumentAction) => "doc-action",
        nameof(InitialDocumentExemption) => "exemption",
        nameof(InitialDocumentExemptionRun) => "exemption-run",
        nameof(InitialExemptionPreparation) => "exemption-preparation",
        _ => throw new InvalidOperationException("業務項目の型が未定義です。")
    };

    internal static string Id(object item) => item switch
    {
        User u => User(u.UserId),
        UserIdentity i => $"identity:{i.Id:D}",
        UserInvitation i => Invite(i.Id),
        ClaimsSyncState s => Claims(s.UserId),
        UserAuditLog a => $"audit:{a.Id:D}",
        FriendCode c => Code(c.UserId),
        FriendRegistration f => Friend(f.UserId, f.FriendId),
        DocumentVersion d => Document(d.Kind, d.Version),
        DocumentAction a => $"doc-action:{a.UserId:D}:{a.Kind}:{a.Version}",
        InitialDocumentExemption e => Exemption(e.UserId, e.Kind),
        InitialDocumentExemptionRun r => $"exemption-run:{r.Id}",
        InitialExemptionPreparation => "exemption-preparation:1",
        _ => throw new InvalidOperationException("業務項目のキーが未定義です。")
    };

    internal static IEnumerable<UniqueKey> Reservations(object item)
    {
        switch (item)
        {
            case User u:
                yield return new("email", [NormalizeEmail(u.Email)]);
                if (u.EntraObjectId is { } oid)
                    yield return new("entra", [oid.ToString("D")]);
                break;
            case UserIdentity i:
                yield return new("issuer-uid", [i.Issuer, i.ExternalUserId]);
                if (i.RevokedAt is null)
                    yield return new("active-identity", [i.UserId.ToString("D"), i.IdentityProvider]);
                break;
            case UserInvitation i:
                yield return new("token", [Convert.ToBase64String(i.TokenHash)]);
                break;
            case FriendCode c:
                yield return new("friend-code", [c.Code]);
                break;
            case DocumentVersion d:
                yield return new("effective-at", [d.Kind, d.EffectiveAt.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
                break;
            case UserAuditLog { IsOperationReceipt: true } a:
                string[] scope = a.ActorIdKind switch
                {
                    UserAuditIdKinds.FirebaseUid => [a.ActorFirebaseIssuer!, a.ActorFirebaseUid!],
                    UserAuditIdKinds.MaintenanceOperator => [],
                    _ => [a.ActorUserId.ToString("D")]
                };
                yield return new($"receipt:{a.ActorIdKind}", [.. scope, a.Action, a.OperationId!]);
                break;
        }
    }

    internal sealed record UniqueKey(string Space, string[] Parts)
    {
        internal string Id => Space.StartsWith("receipt:", StringComparison.Ordinal)
            ? $"{Space}:{Hash(Parts)}" : $"unique:{Space}:{Hash(Parts)}";
    }
}
