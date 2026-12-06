using System.Text.Json;
using Microsoft.Extensions.Options;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Configuration;
using Saas.Bi.Api.Security;

namespace Saas.Bi.Api.Integrations.Identity;

internal sealed class IdentityAuthorizationClient(
    HttpClient httpClient,
    IOptions<ProvidersOptions> options,
    ILogger<IdentityAuthorizationClient> logger)
    : IIdentityAuthorizationClient
{
    public const string ProviderName = "Identity";
    public const string AuthMeRelativePath = "/v1/auth/me";

    private readonly HttpClient _httpClient = httpClient;
    private readonly int _maxResponseBytes = options.Value.Identity.MaxResponseBytes;
    private readonly TimeSpan _timeout = TimeSpan.FromSeconds(options.Value.Identity.TimeoutSeconds);
    private readonly ILogger<IdentityAuthorizationClient> _logger = logger;

    public async Task<EffectiveAuthorizationResult> VerifyEffectiveAuthorizationAsync(
        BiActorContext actor,
        string bearerToken,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);

        var httpResult = await ProviderHttpHelper.SendGetWithBearerAsync(
            _httpClient,
            ProviderName,
            AuthMeRelativePath,
            bearerToken,
            _maxResponseBytes,
            _timeout,
            _logger,
            cancellationToken);

        return httpResult.Kind switch
        {
            ProviderHttpOutcomeKind.Success => ValidateProfilePayload(actor, httpResult.BodyBytes!),
            ProviderHttpOutcomeKind.Unauthorized => EffectiveAuthorizationResult.Unauthenticated(BiErrorCodes.IdentityUnauthenticated),
            ProviderHttpOutcomeKind.Forbidden => EffectiveAuthorizationResult.Forbidden(BiErrorCodes.IdentityForbidden),
            ProviderHttpOutcomeKind.NotFound => EffectiveAuthorizationResult.Forbidden(BiErrorCodes.IdentityTenantNotFound),
            _ => EffectiveAuthorizationResult.ServiceUnavailable(BiErrorCodes.IdentityUnavailable)
        };
    }

    private EffectiveAuthorizationResult ValidateProfilePayload(BiActorContext actor, byte[] bodyBytes)
    {
        if (!TryParseRequiredFields(bodyBytes, out var profile))
        {
            _logger.LogWarning("Identity /v1/auth/me returned an incompatible, incomplete, or ambiguous payload.");
            return EffectiveAuthorizationResult.ServiceUnavailable(BiErrorCodes.IdentityIncompatiblePayload);
        }

        if (!profile.Active)
        {
            _logger.LogWarning("Identity /v1/auth/me reported an inactive account.");
            return EffectiveAuthorizationResult.Forbidden(BiErrorCodes.AccountDisabled);
        }

        if (profile.MustChangePassword)
        {
            return EffectiveAuthorizationResult.Forbidden(BiErrorCodes.IdentityForbidden);
        }

        if (profile.Id != actor.AccountId
            || !string.Equals(profile.Role, actor.Role, StringComparison.Ordinal)
            || profile.TenantId != actor.TenantId)
        {
            _logger.LogWarning("Identity /v1/auth/me reported an actor or scope mismatch.");
            return EffectiveAuthorizationResult.Forbidden(BiErrorCodes.ActorMismatch);
        }

        return EffectiveAuthorizationResult.Authorized();
    }

    private static bool TryParseRequiredFields(byte[] bodyBytes, out IdentityAccountSummary summary)
    {
        summary = default;

        try
        {
            using var doc = JsonDocument.Parse(bodyBytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !HasUniquePropertyNames(root))
            {
                return false;
            }

            if (!TryReadRequiredGuid(root, "id", out var id)
                || !TryReadNullableGuid(root, "tenantId", out var tenantId)
                || !TryReadRequiredString(root, "role", out var role)
                || !TryReadRequiredBool(root, "active", out var active)
                || !TryReadRequiredBool(root, "mustChangePassword", out var mustChangePassword))
            {
                return false;
            }

            summary = new IdentityAccountSummary(id, tenantId, role, active, mustChangePassword);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool HasUniquePropertyNames(JsonElement element)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in element.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryReadRequiredGuid(JsonElement root, string name, out Guid value)
    {
        value = Guid.Empty;
        return root.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.String
            && Guid.TryParse(prop.GetString(), out value)
            && value != Guid.Empty;
    }

    private static bool TryReadNullableGuid(JsonElement root, string name, out Guid? value)
    {
        value = null;
        if (!root.TryGetProperty(name, out var prop))
        {
            return false;
        }

        if (prop.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (prop.ValueKind == JsonValueKind.String
            && Guid.TryParse(prop.GetString(), out var parsed)
            && parsed != Guid.Empty)
        {
            value = parsed;
            return true;
        }

        return false;
    }

    private static bool TryReadRequiredString(JsonElement root, string name, out string value)
    {
        value = string.Empty;
        if (!root.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var candidate = prop.GetString();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        value = candidate;
        return true;
    }

    private static bool TryReadRequiredBool(JsonElement root, string name, out bool value)
    {
        value = false;
        if (!root.TryGetProperty(name, out var prop))
        {
            return false;
        }

        if (prop.ValueKind == JsonValueKind.True)
        {
            value = true;
            return true;
        }

        if (prop.ValueKind == JsonValueKind.False)
        {
            value = false;
            return true;
        }

        return false;
    }

    private readonly record struct IdentityAccountSummary(
        Guid Id,
        Guid? TenantId,
        string Role,
        bool Active,
        bool MustChangePassword);
}
