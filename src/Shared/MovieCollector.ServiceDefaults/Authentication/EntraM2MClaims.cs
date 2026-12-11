using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.Extensions.Hosting;

internal static class EntraM2MClaims
{
    internal static bool IsValid(SecurityToken token, EntraM2MSettings settings)
    {
        try
        {
            var encoded = token switch
            {
                JsonWebToken jwt => jwt.EncodedPayload,
                JwtSecurityToken jwt => jwt.RawPayload,
                _ => ""
            };
            using var document = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(encoded), new JsonDocumentOptions { MaxDepth = 16 });
            var payload = document.RootElement;
            return payload.ValueKind == JsonValueKind.Object &&
                payload.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() == payload.EnumerateObject().Count() &&
                HasString(payload, "iss", settings.ValidIssuer) && HasString(payload, "aud", settings.Audience) &&
                HasString(payload, "ver", settings.TokenVersion) && HasString(payload, "idtyp", "app") &&
                TryString(payload, "tid", out var tenant) && Guid.TryParseExact(tenant, "D", out var tenantId) &&
                tenantId == Guid.Parse(settings.TenantId) && !payload.TryGetProperty("scp", out _) &&
                !payload.TryGetProperty(EntraM2MDefaults.DisabledRoleClaimType, out _) &&
                TryString(payload, settings.CallerClaim, out var client) && EntraM2MSettings.IsId(client) &&
                payload.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Array &&
                roles.GetArrayLength() > 0 && roles.EnumerateArray().All(r => r.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(r.GetString()));
        }
        catch (Exception exception) when (exception is JsonException or FormatException or ArgumentException)
        {
            return false;
        }
    }

    private static bool HasString(JsonElement element, string name, string value) =>
        TryString(element, name, out var actual) && actual == value;

    private static bool TryString(JsonElement element, string name, out string value)
    {
        value = "";
        if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String) return false;
        value = property.GetString()!;
        return true;
    }
}
