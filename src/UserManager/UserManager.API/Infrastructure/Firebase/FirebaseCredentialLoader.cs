using System.Security.Cryptography;
using System.Text.Json;
using Google.Apis.Auth.OAuth2;

namespace UserManager.API.Infrastructure.Firebase;

internal static class FirebaseCredentialLoader
{
    private const int MaximumBytes = 64 * 1024;

    internal static GoogleCredential Load(FirebaseAdminSettings settings)
    {
        try
        {
            using var file = File.OpenRead(settings.CredentialFile);
            // 長さ確認後の増大も制限する。資格情報をログや例外へ含めない。
            var bytes = new byte[MaximumBytes + 1];
            try
            {
                var count = 0;
                while (count < bytes.Length)
                {
                    var read = file.Read(bytes, count, bytes.Length - count);
                    if (read == 0) break;
                    count += read;
                }
                if (count > MaximumBytes) throw new InvalidOperationException();
                using var document = JsonDocument.Parse(bytes.AsMemory(0, count), new JsonDocumentOptions { MaxDepth = 8 });
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object ||
                    root.EnumerateObject().GroupBy(p => p.Name, StringComparer.Ordinal).Any(g => g.Count() != 1) ||
                    Get(root, "type") != "service_account" || Get(root, "project_id") != settings.ProjectId ||
                    Get(root, "token_uri") != "https://oauth2.googleapis.com/token")
                    throw new InvalidOperationException();

                var email = Get(root, "client_email");
                var keyId = Get(root, "private_key_id");
                if (!email.EndsWith($"@{settings.ProjectId}.iam.gserviceaccount.com", StringComparison.Ordinal) ||
                    email.Length > 254 || email.Any(char.IsWhiteSpace) ||
                    string.IsNullOrWhiteSpace(keyId))
                    throw new InvalidOperationException();

                // 汎用JSON/ADCローダーを使わず、外部URLやexternal_accountへの切替を防ぐ。
                var initializer = new ServiceAccountCredential.Initializer(email)
                {
                    ProjectId = settings.ProjectId,
                    KeyId = keyId
                }.FromPrivateKey(Get(root, "private_key"));
                return GoogleCredential.FromServiceAccountCredential(new ServiceAccountCredential(initializer));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }
        }
        catch (Exception)
        {
            // 元例外のMessage、Data、InnerExceptionにJSONやパスが含まれる可能性がある。
            throw new InvalidOperationException("Firebase管理用サービスアカウント資格情報を読み込めませんでした。");
        }
    }

    private static string Get(JsonElement root, string name) => root.GetProperty(name).GetString() ?? "";
}
