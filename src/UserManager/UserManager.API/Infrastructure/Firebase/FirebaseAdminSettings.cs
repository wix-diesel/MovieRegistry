using System.Text.RegularExpressions;

namespace UserManager.API.Infrastructure.Firebase;

internal sealed class FirebaseAdminSettings
{
    internal bool Enabled { get; init; }
    internal string ProjectId { get; init; } = "";
    internal string CredentialFile { get; init; } = "";

    internal static FirebaseAdminSettings Read(IConfiguration configuration)
    {
        var enabledValue = configuration["FirebaseAdmin:Enabled"];
        if (enabledValue is not null && !bool.TryParse(enabledValue, out _))
            throw new InvalidOperationException("FirebaseAdmin:Enabledには真偽値を指定してください。");

        var enabled = bool.TryParse(enabledValue, out var value) && value;
        // SDK がプロセス環境変数を直接読むため、通常の設定と合わせて検査する。
        configuration.RejectFirebaseEmulatorConfiguration();

        var settings = new FirebaseAdminSettings
        {
            Enabled = enabled,
            ProjectId = configuration["Firebase:ProjectId"] ?? "",
            CredentialFile = configuration["FirebaseAdmin:CredentialFile"] ?? ""
        };
        if (!enabled) return settings;

        if (!Regex.IsMatch(settings.ProjectId, @"\A[a-z][a-z0-9-]{4,28}[a-z0-9]\z", RegexOptions.CultureInvariant) ||
            configuration["FirebaseAdmin:CredentialSource"] != "ServiceAccountFile" ||
            !Path.IsPathFullyQualified(settings.CredentialFile))
            throw new InvalidOperationException("Firebase管理SDKのProjectId、CredentialSource、CredentialFileを確認してください。");

        return settings;
    }
}
