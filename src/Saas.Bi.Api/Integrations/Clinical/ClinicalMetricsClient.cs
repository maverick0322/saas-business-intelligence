using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Configuration;
using Saas.Bi.Api.Integrations.Platform;

namespace Saas.Bi.Api.Integrations.Clinical;

internal sealed class ClinicalMetricsClient(
    HttpClient httpClient,
    IOptions<ProvidersOptions> options,
    ILogger<ClinicalMetricsClient> logger)
    : IClinicalMetricsClient
{
    public const string ProviderName = "Clinical";
    public const string ClinicEncountersRelativePath = "/v1/metrics/clinic/encounters";
    public const string ExpectedKpiKey = "COMPLETED_ENCOUNTERS";

    private readonly HttpClient _httpClient = httpClient;
    private readonly int _maxResponseBytes = options.Value.Clinical.MaxResponseBytes;
    private readonly TimeSpan _timeout = TimeSpan.FromSeconds(options.Value.Clinical.TimeoutSeconds);
    private readonly ILogger<ClinicalMetricsClient> _logger = logger;

    public async Task<ProviderFetchResult<ClinicEncountersEnvelopeDto>> GetClinicEncountersAsync(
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
                ProviderFetchResult<ClinicEncountersEnvelopeDto>.SecurityRejected(BiErrorCodes.ProviderSecurityRejected),
            _ => ProviderFetchResult<ClinicEncountersEnvelopeDto>.Unavailable(BiErrorCodes.ClinicalUnavailable)
        };
    }

    private static string BuildPath(DashboardPeriod? period)
    {
        if (period is null)
        {
            return ClinicEncountersRelativePath;
        }

        var from = period.FromDateGmt6.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var to = period.ToDateGmt6.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"{ClinicEncountersRelativePath}?fromDateGmt6={from}&toDateGmt6={to}";
    }

    private ProviderFetchResult<ClinicEncountersEnvelopeDto> ParseAndValidate(
        byte[] bodyBytes,
        DashboardPeriod? requestedPeriod)
    {
        if (!TryParseEnvelope(bodyBytes, requestedPeriod, out var envelope))
        {
            _logger.LogWarning("Clinical clinic encounters response violated expected BI contract.");
            return ProviderFetchResult<ClinicEncountersEnvelopeDto>.Unavailable(
                BiErrorCodes.ClinicalIncompatiblePayload);
        }

        return ProviderFetchResult<ClinicEncountersEnvelopeDto>.Success(envelope!);
    }

    private static bool TryParseEnvelope(
        byte[] bodyBytes,
        DashboardPeriod? requestedPeriod,
        out ClinicEncountersEnvelopeDto? envelope)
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

                envelope = new ClinicEncountersEnvelopeDto(
                    kpiKey, status, null, evaluatedAtGmt6,
                    pStart?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    pEnd?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    reason);
                return true;
            }

            if (!MatchesRequestedPeriod(requestedPeriod, pStart, pEnd) || !TryParseData(dataEl, out var data))
            {
                return false;
            }

            envelope = new ClinicEncountersEnvelopeDto(
                kpiKey, status, data, evaluatedAtGmt6,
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

    private static bool TryParseData(JsonElement dataEl, out ClinicEncountersDataDto? data)
    {
        data = null;
        if (!ProviderJsonHelper.HasUniquePropertyNames(dataEl)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataEl, "completedEncounters", out var total)
            || !dataEl.TryGetProperty("bySpecialist", out var bySpecEl)
            || bySpecEl.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        var specialists = new List<SpecialistCompletedEncountersDto>();
        var seen = new HashSet<Guid>();
        long sum = 0;

        foreach (var item in bySpecEl.EnumerateArray())
        {
            if (!ProviderJsonHelper.HasUniquePropertyNames(item)
                || !ProviderJsonHelper.TryReadRequiredGuid(item, "specialistId", out var specialistId)
                || !seen.Add(specialistId)
                || !ProviderJsonHelper.TryReadNonNegativeInt64(item, "completedEncounters", out var count))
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

            specialists.Add(new SpecialistCompletedEncountersDto(specialistId, count));
        }

        if (sum != total)
        {
            return false;
        }

        data = new ClinicEncountersDataDto(total, specialists);
        return true;
    }
}
