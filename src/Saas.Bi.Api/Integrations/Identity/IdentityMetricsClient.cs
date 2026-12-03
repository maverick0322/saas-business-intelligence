using System.Text.Json;
using Microsoft.Extensions.Options;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Configuration;
using Saas.Bi.Api.Integrations.Platform;

namespace Saas.Bi.Api.Integrations.Identity;

internal sealed class IdentityMetricsClient(
    HttpClient httpClient,
    IOptions<ProvidersOptions> options,
    ILogger<IdentityMetricsClient> logger)
    : IIdentityMetricsClient
{
    public const string ProviderName = "Identity";
    public const string EnabledAccountsRelativePath = "/v1/metrics/platform/enabled-accounts";
    public const string ExpectedKpiKey = "ENABLED_ACCOUNTS_BY_TENANT";

    private readonly HttpClient _httpClient = httpClient;
    private readonly int _maxResponseBytes = options.Value.Identity.MaxResponseBytes;
    private readonly TimeSpan _timeout = TimeSpan.FromSeconds(options.Value.Identity.TimeoutSeconds);
    private readonly ILogger<IdentityMetricsClient> _logger = logger;

    public async Task<ProviderFetchResult<IdentityEnabledAccountsEnvelopeDto>> GetEnabledAccountsByTenantAsync(
        string bearerToken,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);

        var httpResult = await ProviderHttpHelper.SendGetWithBearerAsync(
            _httpClient,
            ProviderName,
            EnabledAccountsRelativePath,
            bearerToken,
            _maxResponseBytes,
            _timeout,
            _logger,
            cancellationToken);

        return httpResult.Kind switch
        {
            ProviderHttpOutcomeKind.Success => ParseAndValidate(httpResult.BodyBytes!),
            ProviderHttpOutcomeKind.Unauthorized or ProviderHttpOutcomeKind.Forbidden =>
                ProviderFetchResult<IdentityEnabledAccountsEnvelopeDto>.SecurityRejected(BiErrorCodes.ProviderSecurityRejected),
            _ => ProviderFetchResult<IdentityEnabledAccountsEnvelopeDto>.Unavailable(BiErrorCodes.IdentityMetricsUnavailable)
        };
    }

    private ProviderFetchResult<IdentityEnabledAccountsEnvelopeDto> ParseAndValidate(byte[] bodyBytes)
    {
        if (!TryParseEnvelope(bodyBytes, out var envelope))
        {
            _logger.LogWarning("Identity enabled-accounts response violated expected BI contract.");
            return ProviderFetchResult<IdentityEnabledAccountsEnvelopeDto>.Unavailable(
                BiErrorCodes.IdentityMetricsIncompatiblePayload);
        }

        return ProviderFetchResult<IdentityEnabledAccountsEnvelopeDto>.Success(envelope!);
    }

    private static bool TryParseEnvelope(
        byte[] bodyBytes,
        out IdentityEnabledAccountsEnvelopeDto? envelope)
    {
        envelope = null;
        try
        {
            using var doc = JsonDocument.Parse(bodyBytes);
            var root = doc.RootElement;
            if (!ProviderJsonHelper.HasUniquePropertyNames(root)
                || !ProviderJsonHelper.TryReadRequiredString(root, "kpiKey", out var kpiKey)
                || !string.Equals(kpiKey, ExpectedKpiKey, StringComparison.Ordinal)
                || !ProviderJsonHelper.TryReadRequiredString(root, "status", out var status)
                || !KpiStatus.IsValid(status)
                || !ProviderJsonHelper.TryReadStrictGmt6Timestamp(root, "evaluatedAtGmt6", out var evaluatedAtGmt6)
                || !ProviderJsonHelper.TryReadNullableString(root, "reason", out var reason)
                || !root.TryGetProperty("coverage", out var coverageEl)
                || !ProviderCoverageValidator.TryParse(coverageEl, out var coverage)
                || !root.TryGetProperty("data", out var dataEl))
            {
                return false;
            }

            if (!string.Equals(status, KpiStatus.Available, StringComparison.Ordinal))
            {
                if (dataEl.ValueKind != JsonValueKind.Null)
                {
                    return false;
                }

                envelope = new IdentityEnabledAccountsEnvelopeDto(kpiKey, status, null, coverage!, evaluatedAtGmt6, reason);
                return true;
            }

            if (!TryParseData(dataEl, out var data))
            {
                return false;
            }

            envelope = new IdentityEnabledAccountsEnvelopeDto(kpiKey, status, data, coverage!, evaluatedAtGmt6, reason);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryParseData(
        JsonElement dataEl,
        out IdentityEnabledAccountsDataDto? data)
    {
        data = null;
        if (!ProviderJsonHelper.HasUniquePropertyNames(dataEl)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataEl, "totalEnabledAccounts", out var total)
            || !dataEl.TryGetProperty("byTenant", out var byTenantEl)
            || byTenantEl.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var items = new List<TenantEnabledAccountsDto>();
        var seenTenants = new HashSet<Guid>();
        long sum = 0;

        foreach (var itemEl in byTenantEl.EnumerateArray())
        {
            if (!ProviderJsonHelper.HasUniquePropertyNames(itemEl)
                || !ProviderJsonHelper.TryReadRequiredGuid(itemEl, "tenantId", out var tenantId)
                || !seenTenants.Add(tenantId)
                || !ProviderJsonHelper.TryReadNonNegativeInt64(itemEl, "enabledAccounts", out var count))
            {
                return false;
            }

            try
            {
                checked { sum += count; }
            }
            catch (OverflowException)
            {
                return false;
            }

            items.Add(new TenantEnabledAccountsDto(tenantId, count));
        }

        if (sum != total)
        {
            return false;
        }

        data = new IdentityEnabledAccountsDataDto(total, items);
        return true;
    }
}
