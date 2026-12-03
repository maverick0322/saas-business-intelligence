using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Configuration;
using Saas.Bi.Api.Integrations.Platform;

namespace Saas.Bi.Api.Integrations.Documents;

internal sealed class DocumentsMetricsClient(
    HttpClient httpClient,
    IOptions<ProvidersOptions> options,
    ILogger<DocumentsMetricsClient> logger)
    : IDocumentsMetricsClient
{
    public const string ProviderName = "Documents";
    public const string PlatformConsumptionRelativePath = "/v1/metrics/platform/consumption";
    public const string ExpectedKpiKey = "DOCUMENT_CONSUMPTION";

    private readonly HttpClient _httpClient = httpClient;
    private readonly int _maxResponseBytes = options.Value.Documents.MaxResponseBytes;
    private readonly TimeSpan _timeout = TimeSpan.FromSeconds(options.Value.Documents.TimeoutSeconds);
    private readonly ILogger<DocumentsMetricsClient> _logger = logger;

    public async Task<ProviderFetchResult<DocumentsPlatformConsumptionEnvelopeDto>> GetPlatformConsumptionAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);

        var path = BuildPath(period);
        var httpResult = await ProviderHttpHelper.SendGetWithBearerAsync(
            _httpClient,
            ProviderName,
            path,
            bearerToken,
            _maxResponseBytes,
            _timeout,
            _logger,
            cancellationToken);

        return httpResult.Kind switch
        {
            ProviderHttpOutcomeKind.Success => ParseAndValidate(httpResult.BodyBytes!, period),
            ProviderHttpOutcomeKind.Unauthorized or ProviderHttpOutcomeKind.Forbidden =>
                ProviderFetchResult<DocumentsPlatformConsumptionEnvelopeDto>.SecurityRejected(BiErrorCodes.ProviderSecurityRejected),
            _ => ProviderFetchResult<DocumentsPlatformConsumptionEnvelopeDto>.Unavailable(BiErrorCodes.DocumentsUnavailable)
        };
    }

    private static string BuildPath(DashboardPeriod? period)
    {
        if (period is null)
        {
            return PlatformConsumptionRelativePath;
        }

        var from = period.FromDateGmt6.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var to = period.ToDateGmt6.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"{PlatformConsumptionRelativePath}?fromDateGmt6={from}&toDateGmt6={to}";
    }

    private ProviderFetchResult<DocumentsPlatformConsumptionEnvelopeDto> ParseAndValidate(
        byte[] bodyBytes,
        DashboardPeriod? requestedPeriod)
    {
        if (!TryParseEnvelope(bodyBytes, requestedPeriod, out var envelope))
        {
            _logger.LogWarning("Documents platform consumption response violated expected BI contract.");
            return ProviderFetchResult<DocumentsPlatformConsumptionEnvelopeDto>.Unavailable(
                BiErrorCodes.DocumentsIncompatiblePayload);
        }

        return ProviderFetchResult<DocumentsPlatformConsumptionEnvelopeDto>.Success(envelope!);
    }

    private static bool TryParseEnvelope(
        byte[] bodyBytes,
        DashboardPeriod? requestedPeriod,
        out DocumentsPlatformConsumptionEnvelopeDto? envelope)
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
                || !ProviderJsonHelper.TryReadNullableDateOnly(root, "periodStartGmt6", out var pStart)
                || !ProviderJsonHelper.TryReadNullableDateOnly(root, "periodEndGmt6", out var pEnd)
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

                envelope = new DocumentsPlatformConsumptionEnvelopeDto(
                    kpiKey, status, null, coverage!, evaluatedAtGmt6,
                    pStart?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    pEnd?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    reason);
                return true;
            }

            if (!MatchesRequestedPeriod(requestedPeriod, pStart, pEnd) || !TryParseData(dataEl, out var data))
            {
                return false;
            }

            envelope = new DocumentsPlatformConsumptionEnvelopeDto(
                kpiKey, status, data, coverage!, evaluatedAtGmt6,
                pStart?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                pEnd?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                reason);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool MatchesRequestedPeriod(DashboardPeriod? requested, DateOnly? actualStart, DateOnly? actualEnd) =>
        requested is null
            ? actualStart is null && actualEnd is null
            : actualStart == requested.FromDateGmt6 && actualEnd == requested.ToDateGmt6;

    private static bool TryParseData(JsonElement dataEl, out DocumentsPlatformConsumptionDataDto? data)
    {
        data = null;
        if (!ProviderJsonHelper.HasUniquePropertyNames(dataEl)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataEl, "totalDocuments", out var totalDocs)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataEl, "totalSizeKb", out var totalSizeKb)
            || !dataEl.TryGetProperty("byTenant", out var byTenantEl)
            || byTenantEl.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var tenants = new List<TenantDocumentConsumptionDto>();
        var seenTenants = new HashSet<Guid>();
        long sumDocs = 0;
        long sumSizeKb = 0;

        foreach (var itemEl in byTenantEl.EnumerateArray())
        {
            if (!ProviderJsonHelper.HasUniquePropertyNames(itemEl)
                || !ProviderJsonHelper.TryReadRequiredGuid(itemEl, "tenantId", out var tenantId)
                || !seenTenants.Add(tenantId)
                || !ProviderJsonHelper.TryReadNonNegativeInt64(itemEl, "totalDocuments", out var docs)
                || !ProviderJsonHelper.TryReadNonNegativeInt64(itemEl, "totalSizeKb", out var sizeKb))
            {
                return false;
            }

            try
            {
                checked
                {
                    sumDocs += docs;
                    sumSizeKb += sizeKb;
                }
            }
            catch (OverflowException)
            {
                return false;
            }

            tenants.Add(new TenantDocumentConsumptionDto(tenantId, docs, sizeKb));
        }

        if (sumDocs != totalDocs || sumSizeKb != totalSizeKb)
        {
            return false;
        }

        data = new DocumentsPlatformConsumptionDataDto(totalDocs, totalSizeKb, tenants);
        return true;
    }
}
