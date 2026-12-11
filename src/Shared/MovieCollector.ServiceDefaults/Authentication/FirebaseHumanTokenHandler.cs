using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Extensions.Hosting;

internal sealed class FirebaseHumanTokenHandler : JsonWebTokenHandler
{
    private readonly FirebaseSigningKeyCache _keys;
    private readonly FirebaseHumanSettings _settings;
    private readonly TimeProvider _clock;

    internal FirebaseHumanTokenHandler(FirebaseSigningKeyCache keys, FirebaseHumanSettings settings, TimeProvider clock)
    {
        _keys = keys;
        _settings = settings;
        _clock = clock;
        MapInboundClaims = false;
        MaximumTokenSizeInBytes = 16 * 1024;
    }

    /// <summary>固定公開鍵で署名を検証し、署名済みの元 JSON でクレームの型を検査する。</summary>
    public override async Task<TokenValidationResult> ValidateTokenAsync(string token, TokenValidationParameters validationParameters)
    {
        try
        {
            if (token.Length > MaximumTokenSizeInBytes || !CanReadToken(token)) return Invalid();
            var parts = token.Split('.');
            if (parts.Length != 3 || parts[2].Length == 0) return Invalid();
            using var header = ParsePart(parts[0]);
            if (!HasUniqueProperties(header.RootElement) ||
                !IsString(header.RootElement, "alg", out var alg) || alg != SecurityAlgorithms.RsaSha256 ||
                !IsString(header.RootElement, "kid", out var kid) || string.IsNullOrWhiteSpace(kid) || kid.Length > 256 ||
                header.RootElement.TryGetProperty("crit", out _)) return Invalid();
            var key = await _keys.GetKeyAsync(kid);
            if (key is null) return Invalid();
            var parameters = validationParameters.Clone();
            parameters.IssuerSigningKey = key;
            var result = await base.ValidateTokenAsync(token, parameters);
            // ライブラリ例外に元トークンや個人クレームを残さない。
            if (!result.IsValid) return Invalid();
            using var payload = ParsePart(parts[1]);
            return ValidClaims(payload.RootElement) ? result : Invalid();
        }
        catch (FirebaseSigningKeysUnavailableException exception)
        {
            return new TokenValidationResult { IsValid = false, Exception = exception };
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or FormatException or SecurityTokenException)
        {
            return Invalid();
        }
    }

    private bool ValidClaims(JsonElement payload)
    {
        var latest = _clock.GetUtcNow().ToUnixTimeSeconds() + 30;
        if (!HasUniqueProperties(payload) ||
            !IsString(payload, "iss", out var issuer) || issuer != $"https://securetoken.google.com/{_settings.ProjectId}" ||
            !IsString(payload, "aud", out var audience) || audience != _settings.ProjectId ||
            !IsString(payload, "sub", out var subject) || string.IsNullOrWhiteSpace(subject) || subject.Length > 128 ||
            !IsInteger(payload, "exp", out var exp) || exp <= latest - 60 ||
            !IsInteger(payload, "iat", out var iat) || iat > latest || iat >= exp ||
            !IsInteger(payload, "auth_time", out var authTime) || authTime > latest || authTime > iat + 30 ||
            !payload.TryGetProperty("firebase", out var firebase) || !IsString(firebase, "sign_in_provider", out var provider) ||
            !IsAllowedProvider(provider, payload)) return false;
        if (payload.TryGetProperty("role", out var role) && (role.ValueKind != JsonValueKind.String ||
            role.GetString() is not (AppRoles.User or AppRoles.Writer or AppRoles.Admin))) return false;
        if (payload.TryGetProperty("app_user_id", out var id) && (id.ValueKind != JsonValueKind.String ||
            !Guid.TryParse(id.GetString(), out var guid) || guid == Guid.Empty)) return false;
        if (payload.TryGetProperty("claims_version", out _) &&
            (!IsInteger(payload, "claims_version", out var version) || version is < 1 or > 9_007_199_254_740_991)) return false;
        if (payload.TryGetProperty("nbf", out _) && !IsInteger(payload, "nbf", out _)) return false;
        return true;
    }

    private bool IsAllowedProvider(string provider, JsonElement payload) => provider == "password"
        ? _settings.PasswordLoginEnabled && payload.TryGetProperty("email_verified", out var verified) &&
            verified.ValueKind == JsonValueKind.True
        : _settings.AllowedProviders.Contains(provider, StringComparer.Ordinal);

    private static bool IsString(JsonElement element, string name, out string value)
    {
        value = "";
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var property) ||
            property.ValueKind != JsonValueKind.String) return false;
        value = property.GetString()!;
        return true;
    }

    private static bool IsInteger(JsonElement element, string name, out long value)
    {
        value = 0;
        return element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.Number &&
            property.TryGetInt64(out value) && value >= 0;
    }

    private static bool HasUniqueProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            return element.EnumerateObject().All(p => names.Add(p.Name) && HasUniqueProperties(p.Value));
        }
        return element.ValueKind != JsonValueKind.Array || element.EnumerateArray().All(HasUniqueProperties);
    }

    private static JsonDocument ParsePart(string part) => JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(part),
        new JsonDocumentOptions { MaxDepth = 16 });

    private static TokenValidationResult Invalid() => new()
    {
        IsValid = false,
        Exception = new SecurityTokenValidationException("Firebase ID トークンが無効です。")
    };
}
