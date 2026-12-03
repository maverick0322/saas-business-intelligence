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
    public const string ContractedCapacityRelativePath = "/v1/bi/aggregates/contracted-capacity";
    public const string ExpectedKpiKey = "platform.tenants_by_operational_state";
    public const string ExpectedContractedCapacityKpiKey = "platform.contracted_capacity";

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

        return MapHttpResult(httpResult, ParseTenantsByState);
    }

    public async Task<ProviderFetchResult<PlatformContractedCapacityEnvelopeDto>> GetContractedCapacityAsync(
        string bearerToken,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);

        var httpResult = await ProviderHttpHelper.SendGetWithBearerAsync(
            _httpClient,
            ProviderName,
            ContractedCapacityRelativePath,
            bearerToken,
            _maxResponseBytes,
            _timeout,
            _logger,
            cancellationToken);

        return MapHttpResult(httpResult, ParseContractedCapacity);
    }

    private static ProviderFetchResult<T> MapHttpResult<T>(
        ProviderHttpResult httpResult,
        Func<byte[], ProviderFetchResult<T>> parser) =>
        httpResult.Kind switch
        {
            ProviderHttpOutcomeKind.Success => parser(httpResult.BodyBytes!),
            ProviderHttpOutcomeKind.Unauthorized or ProviderHttpOutcomeKind.Forbidden =>
                ProviderFetchResult<T>.SecurityRejected(BiErrorCodes.ProviderSecurityRejected),
            _ => ProviderFetchResult<T>.Unavailable(BiErrorCodes.PlatformUnavailable)
        };

    private ProviderFetchResult<PlatformTenantsByStateEnvelopeDto> ParseTenantsByState(byte[] bodyBytes)
    {
        if (!TryParseTenantsByStateEnvelope(bodyBytes, out var envelope))
        {
            _logger.LogWarning("Platform tenants-by-state response violated expected BI contract.");
            return ProviderFetchResult<PlatformTenantsByStateEnvelopeDto>.Unavailable(BiErrorCodes.PlatformIncompatiblePayload);
        }

        return ProviderFetchResult<PlatformTenantsByStateEnvelopeDto>.Success(envelope!);
    }

    private ProviderFetchResult<PlatformContractedCapacityEnvelopeDto> ParseContractedCapacity(byte[] bodyBytes)
    {
        if (!TryParseContractedCapacityEnvelope(bodyBytes, out var envelope))
        {
            _logger.LogWarning("Platform contracted-capacity response violated expected BI contract.");
            return ProviderFetchResult<PlatformContractedCapacityEnvelopeDto>.Unavailable(BiErrorCodes.PlatformIncompatiblePayload);
        }

        return ProviderFetchResult<PlatformContractedCapacityEnvelopeDto>.Success(envelope!);
    }

    private static bool TryParseTenantsByStateEnvelope(
        byte[] bodyBytes,
        out PlatformTenantsByStateEnvelopeDto? envelope)
    {
        envelope = null;
        try
        {
            using var doc = JsonDocument.Parse(bodyBytes);
            var root = doc.RootElement;
            if (!TryReadEnvelopeHeader(root, ExpectedKpiKey, out var status, out var evaluatedAt, out var dataElement))
            {
                return false;
            }

            if (!string.Equals(status, KpiStatus.Available, StringComparison.Ordinal))
            {
                if (dataElement.ValueKind != JsonValueKind.Null)
                {
                    return false;
                }

                envelope = new PlatformTenantsByStateEnvelopeDto(ExpectedKpiKey, status, null, evaluatedAt);
                return true;
            }

            if (!TryParseTenantsByStateData(dataElement, out var data))
            {
                return false;
            }

            envelope = new PlatformTenantsByStateEnvelopeDto(ExpectedKpiKey, status, data, evaluatedAt);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParseTenantsByStateData(
        JsonElement dataElement,
        out PlatformTenantsByOperationalStateDataDto? data)
    {
        data = null;
        if (!ProviderJsonHelper.HasUniquePropertyNames(dataElement)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataElement, "totalTenants", out var totalTenants)
            || !dataElement.TryGetProperty("byOperationalState", out var byStateElement)
            || byStateElement.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var items = new List<PlatformOperationalStateCountDto>();
        var seenStates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long sum = 0;

        foreach (var itemElement in byStateElement.EnumerateArray())
        {
            if (!ProviderJsonHelper.HasUniquePropertyNames(itemElement)
                || !ProviderJsonHelper.TryReadRequiredString(itemElement, "operationalState", out var state)
                || !PlatformOperationalStates.IsValid(state)
                || !seenStates.Add(state)
                || !ProviderJsonHelper.TryReadNonNegativeInt64(itemElement, "count", out var count))
            {
                return false;
            }

            if (!TryAddChecked(ref sum, count))
            {
                return false;
            }

            items.Add(new PlatformOperationalStateCountDto(state, count));
        }

        if (sum != totalTenants)
        {
            return false;
        }

        data = new PlatformTenantsByOperationalStateDataDto(totalTenants, items);
        return true;
    }

    private static bool TryParseContractedCapacityEnvelope(
        byte[] bodyBytes,
        out PlatformContractedCapacityEnvelopeDto? envelope)
    {
        envelope = null;
        try
        {
            using var doc = JsonDocument.Parse(bodyBytes);
            var root = doc.RootElement;
            if (!TryReadEnvelopeHeader(root, ExpectedContractedCapacityKpiKey, out var status, out var evaluatedAt, out var dataElement))
            {
                return false;
            }

            if (!string.Equals(status, KpiStatus.Available, StringComparison.Ordinal))
            {
                if (dataElement.ValueKind != JsonValueKind.Null)
                {
                    return false;
                }

                envelope = new PlatformContractedCapacityEnvelopeDto(ExpectedContractedCapacityKpiKey, status, null, evaluatedAt);
                return true;
            }

            if (!TryParseContractedCapacityData(dataElement, out var data))
            {
                return false;
            }

            envelope = new PlatformContractedCapacityEnvelopeDto(ExpectedContractedCapacityKpiKey, status, data, evaluatedAt);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParseContractedCapacityData(
        JsonElement dataElement,
        out PlatformContractedCapacityDataDto? data)
    {
        data = null;
        if (!ProviderJsonHelper.HasUniquePropertyNames(dataElement)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataElement, "totalTenants", out var totalTenants)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataElement, "tenantsWithPlan", out var tenantsWithPlan)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataElement, "tenantsWithoutPlan", out var tenantsWithoutPlan)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataElement, "tenantsWithApplicableQuota", out var withQuota)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataElement, "tenantsWithoutApplicableQuota", out var withoutQuota)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataElement, "totalEffectiveMaxActiveAccounts", out var totalQuota)
            || !dataElement.TryGetProperty("byPlan", out var byPlanEl)
            || byPlanEl.ValueKind != JsonValueKind.Array
            || !dataElement.TryGetProperty("tenants", out var tenantsEl)
            || tenantsEl.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        if (!TryParsePlanItems(byPlanEl, out var plans)
            || !TryParseTenantCapacityItems(tenantsEl, out var tenants))
        {
            return false;
        }

        if (tenants.Count != totalTenants
            || !TrySumEquals(tenantsWithPlan, tenantsWithoutPlan, totalTenants)
            || !TrySumEquals(withQuota, withoutQuota, totalTenants))
        {
            return false;
        }

        data = new PlatformContractedCapacityDataDto(
            totalTenants,
            tenantsWithPlan,
            tenantsWithoutPlan,
            withQuota,
            withoutQuota,
            totalQuota,
            plans,
            tenants);
        return true;
    }

    private static bool TryParsePlanItems(JsonElement byPlanEl, out List<PlanContractedCapacityDto> plans)
    {
        plans = [];
        var seenPlans = new HashSet<Guid>();

        foreach (var item in byPlanEl.EnumerateArray())
        {
            if (!ProviderJsonHelper.HasUniquePropertyNames(item)
                || !ProviderJsonHelper.TryReadRequiredGuid(item, "planId", out var planId)
                || !seenPlans.Add(planId)
                || !ProviderJsonHelper.TryReadRequiredString(item, "planCode", out var planCode)
                || !ProviderJsonHelper.TryReadRequiredString(item, "planName", out var planName)
                || !ProviderJsonHelper.TryReadNonNegativeInt64(item, "planMaxActiveAccounts", out var planMaxLong)
                || planMaxLong > int.MaxValue
                || !ProviderJsonHelper.TryReadNonNegativeInt64(item, "tenantCount", out var tenantCount)
                || !ProviderJsonHelper.TryReadNonNegativeInt64(item, "totalEffectiveMaxActiveAccounts", out var totalQuota))
            {
                return false;
            }

            plans.Add(new PlanContractedCapacityDto(
                planId,
                planCode,
                planName,
                (int)planMaxLong,
                tenantCount,
                totalQuota));
        }

        return true;
    }

    private static bool TryParseTenantCapacityItems(
        JsonElement tenantsEl,
        out List<TenantContractedCapacityDto> tenants)
    {
        tenants = [];
        var seenTenants = new HashSet<Guid>();

        foreach (var item in tenantsEl.EnumerateArray())
        {
            if (!TryParseSingleTenantCapacity(item, out var tenant) || !seenTenants.Add(tenant!.TenantId))
            {
                return false;
            }

            tenants.Add(tenant);
        }

        return true;
    }

    private static bool TryParseSingleTenantCapacity(
        JsonElement item,
        out TenantContractedCapacityDto? tenant)
    {
        tenant = null;
        if (!ProviderJsonHelper.HasUniquePropertyNames(item)
            || !ProviderJsonHelper.TryReadRequiredGuid(item, "tenantId", out var tenantId)
            || !ProviderJsonHelper.TryReadRequiredString(item, "publicId", out var publicId)
            || !ProviderJsonHelper.TryReadRequiredString(item, "name", out var name)
            || !ProviderJsonHelper.TryReadRequiredString(item, "operationalState", out var opState)
            || !PlatformOperationalStates.IsValid(opState)
            || !ProviderJsonHelper.TryReadRequiredBool(item, "hasPlan", out var hasPlan)
            || !ProviderJsonHelper.TryReadNullableGuid(item, "planId", out var planId)
            || !ProviderJsonHelper.TryReadNullableString(item, "planCode", out var planCode)
            || !ProviderJsonHelper.TryReadNullableString(item, "planName", out var planName)
            || !ProviderJsonHelper.TryReadNullableInt32(item, "planMaxActiveAccounts", out var planMax)
            || !ProviderJsonHelper.TryReadRequiredBool(item, "hasApplicableQuota", out var hasQuota)
            || !ProviderJsonHelper.TryReadNullableInt32(item, "effectiveMaxActiveAccounts", out var effectiveQuota)
            || !ProviderJsonHelper.TryReadNullableDateOnly(item, "validFrom", out var validFrom)
            || !ProviderJsonHelper.TryReadNullableDateOnly(item, "validUntil", out var validUntil)
            || !ProviderJsonHelper.TryReadRequiredString(item, "commercialValidityStatus", out var validityStatus)
            || !PlatformCommercialValidityStatuses.IsValid(validityStatus)
            || !ProviderJsonHelper.TryReadRequiredBool(item, "mayAuthenticate", out var mayAuth))
        {
            return false;
        }

        if (!AreTenantInvariantsValid(hasPlan, planId, planCode, planName, hasQuota, effectiveQuota))
        {
            return false;
        }

        tenant = new TenantContractedCapacityDto(
            tenantId,
            publicId,
            name,
            opState,
            hasPlan,
            planId,
            planCode,
            planName,
            planMax,
            hasQuota,
            effectiveQuota,
            validFrom,
            validUntil,
            validityStatus,
            mayAuth);
        return true;
    }

    private static bool AreTenantInvariantsValid(
        bool hasPlan,
        Guid? planId,
        string? planCode,
        string? planName,
        bool hasQuota,
        int? effectiveQuota)
    {
        if (hasPlan && (!planId.HasValue || planCode is null || planName is null))
        {
            return false;
        }

        if (!hasPlan && planId.HasValue)
        {
            return false;
        }

        if (hasQuota && (!effectiveQuota.HasValue || effectiveQuota.Value < 0))
        {
            return false;
        }

        return hasQuota || !effectiveQuota.HasValue;
    }

    private static bool TryReadEnvelopeHeader(
        JsonElement root,
        string expectedKpiKey,
        out string status,
        out string evaluatedAt,
        out JsonElement dataElement)
    {
        status = string.Empty;
        evaluatedAt = string.Empty;
        dataElement = default;

        return ProviderJsonHelper.HasUniquePropertyNames(root)
            && ProviderJsonHelper.TryReadRequiredString(root, "kpiKey", out var kpiKey)
            && string.Equals(kpiKey, expectedKpiKey, StringComparison.Ordinal)
            && ProviderJsonHelper.TryReadRequiredString(root, "status", out status)
            && KpiStatus.IsValid(status)
            && ProviderJsonHelper.TryReadStrictGmt6Timestamp(root, "evaluatedAt", out evaluatedAt)
            && root.TryGetProperty("data", out dataElement);
    }

    private static bool TryAddChecked(ref long sum, long value)
    {
        try
        {
            checked
            {
                sum += value;
            }
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static bool TrySumEquals(long a, long b, long expected)
    {
        try
        {
            return checked(a + b) == expected;
        }
        catch (OverflowException)
        {
            return false;
        }
    }
}
