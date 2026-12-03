using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Saas.Bi.Api.Security;

internal static class JwtClaimsValidator
{
    public const string ExpectedIssuer = "saas-identity";
    public const string ExpectedAudience = "vital-saas";
    public const string ExpectedAlgorithm = SecurityAlgorithms.RsaSha256;
    public const string ExpectedType = "JWT";

    private static readonly string[] RequiredNonEmptyStrings =
    [
        "sub",
        "email",
        "jti",
        "iss",
        "aud",
        "role",
        "full_name"
    ];

    public static bool IsValid(SecurityToken securityToken)
    {
        if (securityToken is not JsonWebToken token)
        {
            return false;
        }

        try
        {
            var headerBytes = Base64UrlEncoder.DecodeBytes(token.EncodedHeader);
            var payloadBytes = Base64UrlEncoder.DecodeBytes(token.EncodedPayload);

            using var headerDoc = JsonDocument.Parse(headerBytes);
            using var payloadDoc = JsonDocument.Parse(payloadBytes);

            return HasUniqueProperties(headerDoc.RootElement)
                && HasUniqueProperties(payloadDoc.RootElement)
                && HasValidHeader(headerDoc.RootElement)
                && HasValidPayload(payloadDoc.RootElement);
        }
        catch (JsonException)
        {
            return false;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool HasUniqueProperties(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasValidHeader(JsonElement header) =>
        string.Equals(ReadString(header, "alg"), ExpectedAlgorithm, StringComparison.Ordinal)
        && string.Equals(ReadString(header, "typ"), ExpectedType, StringComparison.Ordinal);

    private static bool HasValidPayload(JsonElement payload)
    {
        if (!RequiredNonEmptyStrings.All(name => !string.IsNullOrWhiteSpace(ReadString(payload, name))))
        {
            return false;
        }

        if (!string.Equals(ReadString(payload, "iss"), ExpectedIssuer, StringComparison.Ordinal)
            || !string.Equals(ReadString(payload, "aud"), ExpectedAudience, StringComparison.Ordinal))
        {
            return false;
        }

        var role = ReadString(payload, "role");
        if (!BiRoles.IsKnown(role))
        {
            return false;
        }

        return TryParseNonEmptyGuid(ReadString(payload, "sub"), out _)
            && TryParseNonEmptyGuid(ReadString(payload, "jti"), out _)
            && HasValidTenantClaim(payload, role!)
            && HasValidTimestamps(payload);
    }

    private static bool HasValidTenantClaim(JsonElement payload, string role)
    {
        var hasTenantProperty = payload.TryGetProperty("tenant_id", out var tenantElement);

        if (string.Equals(role, BiRoles.SuperAdmin, StringComparison.Ordinal))
        {
            return !hasTenantProperty;
        }

        return hasTenantProperty
            && tenantElement.ValueKind == JsonValueKind.String
            && TryParseNonEmptyGuid(tenantElement.GetString(), out _);
    }

    private static bool HasValidTimestamps(JsonElement payload) =>
        TryReadInt64(payload, "iat", out var issuedAt)
        && TryReadInt64(payload, "nbf", out var notBefore)
        && TryReadInt64(payload, "exp", out var expiresAt)
        && issuedAt >= 0
        && issuedAt == notBefore
        && expiresAt > issuedAt;

    private static bool TryParseNonEmptyGuid(string? value, out Guid guid) =>
        Guid.TryParse(value, out guid) && guid != Guid.Empty;

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool TryReadInt64(JsonElement element, string name, out long value)
    {
        value = 0;
        return element.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetInt64(out value);
    }
}
