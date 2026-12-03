using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Configuration;
using Saas.Bi.Api.Integrations.Platform;

namespace Saas.Bi.Api.Integrations.Agenda;

internal sealed class AgendaMetricsClient(
    HttpClient httpClient,
    IOptions<ProvidersOptions> options,
    ILogger<AgendaMetricsClient> logger)
    : IAgendaMetricsClient
{
    public const string ProviderName = "Agenda";
    public const string PlatformActivityRelativePath = "/v1/metrics/platform/activity";
    public const string ClinicActivityRelativePath = "/v1/metrics/clinic/activity";
    public const string ExpectedKpiKey = "APPOINTMENT_ACTIVITY";
    public const string ExpectedClinicKpiKey = "AGENDA_ACTIVITY";

    private readonly HttpClient _httpClient = httpClient;
    private readonly int _maxResponseBytes = options.Value.Agenda.MaxResponseBytes;
    private readonly TimeSpan _timeout = TimeSpan.FromSeconds(options.Value.Agenda.TimeoutSeconds);
    private readonly ILogger<AgendaMetricsClient> _logger = logger;

    public async Task<ProviderFetchResult<AgendaPlatformActivityEnvelopeDto>> GetPlatformActivityAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);

        var path = BuildPath(PlatformActivityRelativePath, period);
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
                ProviderFetchResult<AgendaPlatformActivityEnvelopeDto>.SecurityRejected(BiErrorCodes.ProviderSecurityRejected),
            _ => ProviderFetchResult<AgendaPlatformActivityEnvelopeDto>.Unavailable(BiErrorCodes.AgendaUnavailable)
        };
    }

    public async Task<ProviderFetchResult<AgendaClinicActivityEnvelopeDto>> GetClinicActivityAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);

        var path = BuildPath(ClinicActivityRelativePath, period);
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
            ProviderHttpOutcomeKind.Success => ParseAndValidateClinic(httpResult.BodyBytes!, period),
            ProviderHttpOutcomeKind.Unauthorized or ProviderHttpOutcomeKind.Forbidden =>
                ProviderFetchResult<AgendaClinicActivityEnvelopeDto>.SecurityRejected(BiErrorCodes.ProviderSecurityRejected),
            _ => ProviderFetchResult<AgendaClinicActivityEnvelopeDto>.Unavailable(BiErrorCodes.AgendaUnavailable)
        };
    }

    private static string BuildPath(string basePath, DashboardPeriod? period)
    {
        if (period is null)
        {
            return basePath;
        }

        var from = period.FromDateGmt6.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var to = period.ToDateGmt6.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return $"{basePath}?fromDateGmt6={from}&toDateGmt6={to}";
    }

    private ProviderFetchResult<AgendaClinicActivityEnvelopeDto> ParseAndValidateClinic(
        byte[] bodyBytes,
        DashboardPeriod? requestedPeriod)
    {
        if (!TryParseClinicEnvelope(bodyBytes, requestedPeriod, out var envelope))
        {
            _logger.LogWarning("Agenda clinic activity response violated expected BI contract.");
            return ProviderFetchResult<AgendaClinicActivityEnvelopeDto>.Unavailable(
                BiErrorCodes.AgendaIncompatiblePayload);
        }

        return ProviderFetchResult<AgendaClinicActivityEnvelopeDto>.Success(envelope!);
    }

    private static bool TryParseClinicEnvelope(
        byte[] bodyBytes,
        DashboardPeriod? requestedPeriod,
        out AgendaClinicActivityEnvelopeDto? envelope)
    {
        envelope = null;
        try
        {
            using var doc = JsonDocument.Parse(bodyBytes);
            var root = doc.RootElement;
            if (!ProviderJsonHelper.HasUniquePropertyNames(root)
                || !ProviderJsonHelper.TryReadRequiredString(root, "kpiKey", out var kpiKey)
                || !string.Equals(kpiKey, ExpectedClinicKpiKey, StringComparison.Ordinal)
                || !ProviderJsonHelper.TryReadRequiredString(root, "status", out var status)
                || !KpiStatus.IsValid(status)
                || !ProviderJsonHelper.TryReadStrictGmt6Timestamp(root, "evaluatedAtGmt6", out var evaluatedAtGmt6)
                || !ProviderJsonHelper.TryReadNullableDateOnly(root, "periodStartGmt6", out var pStart)
                || !ProviderJsonHelper.TryReadNullableDateOnly(root, "periodEndGmt6", out var pEnd)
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

                envelope = new AgendaClinicActivityEnvelopeDto(
                    kpiKey, status, null, evaluatedAtGmt6,
                    pStart?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    pEnd?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                return true;
            }

            if (!MatchesRequestedPeriod(requestedPeriod, pStart, pEnd)
                || !ProviderJsonHelper.HasUniquePropertyNames(dataEl)
                || !ProviderJsonHelper.TryReadNonNegativeInt64(dataEl, "total", out var total)
                || !dataEl.TryGetProperty("byStatus", out var statusEl)
                || !TryParseStatusBreakdown(statusEl, out var breakdown)
                || !TryVerifyStatusSum(breakdown!, total))
            {
                return false;
            }

            envelope = new AgendaClinicActivityEnvelopeDto(
                kpiKey,
                status,
                new AgendaClinicActivityDataDto(total, breakdown!),
                evaluatedAtGmt6,
                pStart?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                pEnd?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private ProviderFetchResult<AgendaPlatformActivityEnvelopeDto> ParseAndValidate(
        byte[] bodyBytes,
        DashboardPeriod? requestedPeriod)
    {
        if (!TryParseEnvelope(bodyBytes, requestedPeriod, out var envelope))
        {
            _logger.LogWarning("Agenda platform activity response violated expected BI contract.");
            return ProviderFetchResult<AgendaPlatformActivityEnvelopeDto>.Unavailable(
                BiErrorCodes.AgendaIncompatiblePayload);
        }

        return ProviderFetchResult<AgendaPlatformActivityEnvelopeDto>.Success(envelope!);
    }

    private static bool TryParseEnvelope(
        byte[] bodyBytes,
        DashboardPeriod? requestedPeriod,
        out AgendaPlatformActivityEnvelopeDto? envelope)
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

                envelope = new AgendaPlatformActivityEnvelopeDto(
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

            envelope = new AgendaPlatformActivityEnvelopeDto(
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

    private static bool TryParseData(JsonElement dataEl, out AgendaPlatformActivityDataDto? data)
    {
        data = null;
        if (!ProviderJsonHelper.HasUniquePropertyNames(dataEl)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataEl, "total", out var globalTotal)
            || !dataEl.TryGetProperty("byStatus", out var globalStatusEl)
            || !TryParseStatusBreakdown(globalStatusEl, out var globalStatus)
            || !dataEl.TryGetProperty("byTenant", out var byTenantEl)
            || byTenantEl.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        if (!TryVerifyStatusSum(globalStatus!, globalTotal))
        {
            return false;
        }

        if (!TryParseTenantItems(byTenantEl, out var tenants, out var summedTotals, out var summedByStatus))
        {
            return false;
        }

        if (summedTotals != globalTotal || summedByStatus != globalStatus)
        {
            return false;
        }

        data = new AgendaPlatformActivityDataDto(globalTotal, globalStatus!, tenants);
        return true;
    }

    private static bool TryParseTenantItems(
        JsonElement byTenantEl,
        out List<TenantAgendaActivityDto> tenants,
        out long summedTotals,
        out AgendaStatusBreakdownDto? summedByStatus)
    {
        tenants = [];
        summedTotals = 0;
        summedByStatus = null;
        var seenTenants = new HashSet<Guid>();
        long p = 0, c = 0, e = 0, comp = 0, canc = 0, noAsist = 0;

        foreach (var itemEl in byTenantEl.EnumerateArray())
        {
            if (!ProviderJsonHelper.HasUniquePropertyNames(itemEl)
                || !ProviderJsonHelper.TryReadRequiredGuid(itemEl, "tenantId", out var tenantId)
                || !seenTenants.Add(tenantId)
                || !ProviderJsonHelper.TryReadNonNegativeInt64(itemEl, "total", out var tenantTotal)
                || !itemEl.TryGetProperty("byStatus", out var statusEl)
                || !TryParseStatusBreakdown(statusEl, out var status)
                || !TryVerifyStatusSum(status!, tenantTotal))
            {
                return false;
            }

            try
            {
                checked
                {
                    summedTotals += tenantTotal;
                    p += status!.Programada;
                    c += status.Confirmada;
                    e += status.EnCurso;
                    comp += status.Completada;
                    canc += status.Cancelada;
                    noAsist += status.NoAsistio;
                }
            }
            catch (OverflowException)
            {
                return false;
            }

            tenants.Add(new TenantAgendaActivityDto(tenantId, tenantTotal, status!));
        }

        summedByStatus = new AgendaStatusBreakdownDto(p, c, e, comp, canc, noAsist);
        return true;
    }

    private static bool TryParseStatusBreakdown(JsonElement el, out AgendaStatusBreakdownDto? breakdown)
    {
        breakdown = null;
        if (!ProviderJsonHelper.HasUniquePropertyNames(el))
        {
            return false;
        }

        foreach (var prop in el.EnumerateObject())
        {
            if (!AgendaAppointmentStatuses.All.Contains(prop.Name, StringComparer.Ordinal))
            {
                return false;
            }
        }

        if (!ProviderJsonHelper.TryReadNonNegativeInt64(el, AgendaAppointmentStatuses.Programada, out var prog)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(el, AgendaAppointmentStatuses.Confirmada, out var conf)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(el, AgendaAppointmentStatuses.EnCurso, out var enCurso)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(el, AgendaAppointmentStatuses.Completada, out var comp)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(el, AgendaAppointmentStatuses.Cancelada, out var canc)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(el, AgendaAppointmentStatuses.NoAsistio, out var noAsist))
        {
            return false;
        }

        breakdown = new AgendaStatusBreakdownDto(prog, conf, enCurso, comp, canc, noAsist);
        return true;
    }

    private static bool TryVerifyStatusSum(AgendaStatusBreakdownDto status, long expectedTotal)
    {
        try
        {
            return status.Sum() == expectedTotal;
        }
        catch (OverflowException)
        {
            return false;
        }
    }
}
