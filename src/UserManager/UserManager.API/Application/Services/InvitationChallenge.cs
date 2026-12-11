using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace UserManager.API.Application.Services;

internal static class InvitationChallenge
{
    internal const int MaximumFailures = 5;
    internal const string AdminConfirmed = "AdminIdentityConfirmed";
    internal const string MailboxConfirmed = "MailboxChallengeConfirmed";
    internal const string VerifiedProviderEmail = "VerifiedProviderEmail";

    internal static string Generate() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));

    internal static byte[] Hash(string code) => SHA256.HashData(Encoding.ASCII.GetBytes(code));

    internal static DateTime ExpiresAt(UserInvitation invitation, DateTime now) =>
        now.AddMinutes(30) < invitation.ExpiresAt ? now.AddMinutes(30) : invitation.ExpiresAt;

    internal static bool IsCanonical(string? value, int byteLength)
    {
        if (value is null || value.Length != (byteLength * 8 + 5) / 6)
            return false;

        Span<byte> bytes = stackalloc byte[byteLength];
        return Base64Url.TryDecodeFromChars(value, bytes, out var written) && written == byteLength &&
            value == Base64Url.EncodeToString(bytes);
    }
}
