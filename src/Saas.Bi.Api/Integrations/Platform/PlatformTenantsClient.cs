using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Configuration;

namespace Saas.Bi.Api.Integrations.Platform;

internal sealed class PlatformTenantsClient(
    HttpClient httpClient,
    IOptions<ProvidersOptions> options,
    ILogger<PlatformTenantsClient> logger)
    : IPlatformTenantsClient
{
    public const string ProviderName = "Platform";
    public const string TenantsByStateRelativePath = "/v1/bi/aggregates/tenants-by-state";
    public const string ExpectedKpiKey = "platform.tenants_by_operational_state";

    private readonly HttpClient _httpClient = httpClient;
    private readonly int _maxResponseBytes = options.Value.Platform.MaxResponseBytes;
    private readonly TimeSpan _timeout = TimeSpan.FromSeconds(options.Value.Platform.TimeoutSeconds);
    private readonly ILogger<PlatformTenantsClient> _logger = logger;

    public async Task<ProviderFetchResult<PlatformTenantsByStateEnvelopeDto>> GetTenantsByOperationalStateAsync(
        string bearerToken,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);

        var httpResult = await ProviderHttpHelper.SendGetWithBearerAsync(
            _httpClient,
            ProviderName,
            TenantsByStateRelativePath,
            bearerToken,
            _maxResponseBytes,
            _timeout,
            _logger,
            cancellationToken);

        return httpResult.Kind switch
        {
            ProviderHttpOutcomeKind.Success => ParseAndValidate(httpResult.BodyBytes!),
            ProviderHttpOutcomeKind.Unauthorized or ProviderHttpOutcomeKind.Forbidden =>
                ProviderFetchResult<PlatformTenantsByStateEnvelopeDto>.SecurityRejected(BiErrorCodes.ProviderSecurityRejected),
            _ => ProviderFetchResult<PlatformTenantsByStateEnvelopeDto>.Unavailable(BiErrorCodes.PlatformUnavailable)
        };
    }

    private ProviderFetchResult<PlatformTenantsByStateEnvelopeDto> ParseAndValidate(byte[] bodyBytes)
    {
        if (!TryParseEnvelope(bodyBytes, out var envelope))
        {
            _logger.LogWarning("Platform tenants-by-state response violated expected BI contract.");
            return ProviderFetchResult<PlatformTenantsByStateEnvelopeDto>.Unavailable(BiErrorCodes.PlatformIncompatiblePayload);
        }

        return ProviderFetchResult<PlatformTenantsByStateEnvelopeDto>.Success(envelope!);
    }

    private static bool TryParseEnvelope(byte[] bodyBytes, out PlatformTenantsByStateEnvelopeDto? envelope)
    {
        envelope = null;

        try
        {
            using var doc = JsonDocument.Parse(bodyBytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !HasUniquePropertyNames(root))
            {
                return false;
            }

            if (!TryReadRequiredString(root, "kpiKey", out var kpiKey)
                || !string.Equals(kpiKey, ExpectedKpiKey, StringComparison.Ordinal)
                || !TryReadRequiredString(root, "status", out var status)
                || !KpiStatus.IsValid(status)
                || !TryReadValidEvaluatedAt(root, out var evaluatedAt)
                || !root.TryGetProperty("data", out var dataElement))
            {
                return false;
            }

            if (!string.Equals(status, KpiStatus.Available, StringComparison.Ordinal))
            {
                if (dataElement.ValueKind != JsonValueKind.Null)
                {
                    return false;
                }

                envelope = new PlatformTenantsByStateEnvelopeDto(kpiKey, status, null, evaluatedAt);
                return true;
            }

            if (!TryParseAvailableData(dataElement, out var data))
            {
                return false;
            }

            envelope = new PlatformTenantsByStateEnvelopeDto(kpiKey, status, data, evaluatedAt);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParseAvailableData(
        JsonElement dataElement,
        out PlatformTenantsByOperationalStateDataDto? data)
    {
        data = null;
        if (dataElement.ValueKind != JsonValueKind.Object || !HasUniquePropertyNames(dataElement))
        {
            return false;
        }

        if (!TryReadNonNegativeInt64(dataElement, "totalTenants", out var totalTenants)
            || !dataElement.TryGetProperty("byOperationalState", out var byStateElement)
            || byStateElement.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        if (!TryParseStateItems(byStateElement, totalTenants, out var items))
        {
            return false;
        }

        data = new PlatformTenantsByOperationalStateDataDto(totalTenants, items);
        return true;
    }

    private static bool TryParseStateItems(
        JsonElement byStateElement,
        long totalTenants,
        out List<PlatformOperationalStateCountDto> items)
    {
        items = [];
        var seenStates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long sum = 0;

        foreach (var itemElement in byStateElement.EnumerateArray())
        {
            if (itemElement.ValueKind != JsonValueKind.Object
                || !HasUniquePropertyNames(itemElement)
                || !TryReadRequiredString(itemElement, "operationalState", out var state)
                || !PlatformOperationalStates.IsValid(state)
                || !seenStates.Add(state)
                || !TryReadNonNegativeInt64(itemElement, "count", out var count))
            {
                return false;
            }

            try
            {
                checked
                {
                    sum += count;
                }
            }
            catch (OverflowException)
            {
                return false;
            }

            items.Add(new PlatformOperationalStateCountDto(state, count));
        }

        return sum == totalTenants;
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

    private static bool TryReadRequiredString(JsonElement element, string name, out string value)
    {
        value = string.Empty;
        if (!element.TryGetProperty(name, out var prop) || prop.ValueKind != JsonValueKind.String)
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

    private static bool TryReadValidEvaluatedAt(JsonElement element, out string evaluatedAt)
    {
        if (!TryReadRequiredString(element, "evaluatedAt", out evaluatedAt))
        {
            return false;
        }

        return DateTimeOffset.TryParse(
                   evaluatedAt,
                   CultureInfo.InvariantCulture,
                   DateTimeStyles.RoundtripKind,
                   out var parsed)
               && parsed.Offset == Gmt6Clock.FixedOffset;
    }

    private static bool TryReadNonNegativeInt64(JsonElement element, string name, out long value)
    {
        value = 0;
        return element.TryGetProperty(name, out var prop)
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetInt64(out value)
            && value >= 0;
    }
}
