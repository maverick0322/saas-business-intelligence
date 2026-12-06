using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Configuration;
using Saas.Bi.Api.Integrations.Platform;

namespace Saas.Bi.Api.Integrations.Billing;

internal sealed class BillingMetricsClient(
    HttpClient httpClient,
    IOptions<ProvidersOptions> options,
    ILogger<BillingMetricsClient> logger)
    : IBillingMetricsClient
{
    public const string ProviderName = "Billing";
    public const string ClinicPaymentsRelativePath = "/v1/metrics/clinic/payments";
    public const string ClinicCutsRelativePath = "/v1/metrics/clinic/cuts";
    public const string ExpectedPaymentsKpiKey = "RECORDED_PAYMENTS";
    public const string ExpectedCutsKpiKey = "CUTS_STATUS";

    private readonly HttpClient _httpClient = httpClient;
    private readonly int _maxResponseBytes = options.Value.Billing.MaxResponseBytes;
    private readonly TimeSpan _timeout = TimeSpan.FromSeconds(options.Value.Billing.TimeoutSeconds);
    private readonly ILogger<BillingMetricsClient> _logger = logger;

    public async Task<ProviderFetchResult<BillingKpiEnvelopeDto<RecordedPaymentsDataDto>>> GetClinicPaymentsAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);

        var path = BuildPath(ClinicPaymentsRelativePath, period);
        var httpResult = await ProviderHttpHelper.SendGetWithBearerAsync(
            _httpClient,
            ProviderName,
            path,
            bearerToken,
            _maxResponseBytes,
            _timeout,
            _logger,
            cancellationToken);

        return MapResult(httpResult, bytes => ParseAndValidate<RecordedPaymentsDataDto>(bytes, ExpectedPaymentsKpiKey, period, TryParsePaymentsData));
    }

    public async Task<ProviderFetchResult<BillingKpiEnvelopeDto<CutsStatusDataDto>>> GetClinicCutsAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);

        var path = BuildPath(ClinicCutsRelativePath, period);
        var httpResult = await ProviderHttpHelper.SendGetWithBearerAsync(
            _httpClient,
            ProviderName,
            path,
            bearerToken,
            _maxResponseBytes,
            _timeout,
            _logger,
            cancellationToken);

        return MapResult(httpResult, bytes => ParseAndValidate<CutsStatusDataDto>(bytes, ExpectedCutsKpiKey, period, TryParseCutsData));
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

    private static ProviderFetchResult<BillingKpiEnvelopeDto<TData>> MapResult<TData>(
        ProviderHttpResult httpResult,
        Func<byte[], ProviderFetchResult<BillingKpiEnvelopeDto<TData>>> parser) =>
        httpResult.Kind switch
        {
            ProviderHttpOutcomeKind.Success => parser(httpResult.BodyBytes!),
            ProviderHttpOutcomeKind.Unauthorized or ProviderHttpOutcomeKind.Forbidden =>
                ProviderFetchResult<BillingKpiEnvelopeDto<TData>>.SecurityRejected(BiErrorCodes.ProviderSecurityRejected),
            _ => ProviderFetchResult<BillingKpiEnvelopeDto<TData>>.Unavailable(BiErrorCodes.BillingUnavailable)
        };

    private ProviderFetchResult<BillingKpiEnvelopeDto<TData>> ParseAndValidate<TData>(
        byte[] bodyBytes,
        string expectedKpiKey,
        DashboardPeriod? requestedPeriod,
        TryParseDataDelegate<TData> dataParser)
        where TData : class
    {
        if (!TryParseEnvelope(bodyBytes, expectedKpiKey, requestedPeriod, dataParser, out var envelope))
        {
            _logger.LogWarning("Billing response violated expected BI contract (KpiKey={KpiKey}).", expectedKpiKey);
            return ProviderFetchResult<BillingKpiEnvelopeDto<TData>>.Unavailable(
                BiErrorCodes.BillingIncompatiblePayload);
        }

        return ProviderFetchResult<BillingKpiEnvelopeDto<TData>>.Success(envelope!);
    }

    private delegate bool TryParseDataDelegate<TData>(JsonElement dataEl, out TData? data)
        where TData : class;

    private static bool TryParseEnvelope<TData>(
        byte[] bodyBytes,
        string expectedKpiKey,
        DashboardPeriod? requestedPeriod,
        TryParseDataDelegate<TData> dataParser,
        out BillingKpiEnvelopeDto<TData>? envelope)
        where TData : class
    {
        envelope = null;
        try
        {
            using var doc = JsonDocument.Parse(bodyBytes);
            var root = doc.RootElement;
            if (!ProviderJsonHelper.HasUniquePropertyNames(root)
                || !ProviderJsonHelper.TryReadRequiredString(root, "kpiKey", out var kpiKey)
                || !string.Equals(kpiKey, expectedKpiKey, StringComparison.Ordinal)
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

            if (!MatchesRequestedPeriod(requestedPeriod, pStart, pEnd))
            {
                return false;
            }

            if (!string.Equals(status, KpiStatus.Available, StringComparison.Ordinal))
            {
                if (dataEl.ValueKind != JsonValueKind.Null)
                {
                    return false;
                }

                envelope = new BillingKpiEnvelopeDto<TData>(
                    kpiKey, status, null, evaluatedAtGmt6,
                    pStart?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    pEnd?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    reason);
                return true;
            }

            if (!dataParser(dataEl, out var data))
            {
                return false;
            }

            envelope = new BillingKpiEnvelopeDto<TData>(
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

    private static bool TryParsePaymentsData(JsonElement dataEl, out RecordedPaymentsDataDto? data)
    {
        data = null;
        if (!ProviderJsonHelper.HasUniquePropertyNames(dataEl)
            || !ProviderJsonHelper.TryReadNonNegativeDecimal(dataEl, "totalMxn", out var totalMxn)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataEl, "paymentCount", out var paymentCount)
            || !dataEl.TryGetProperty("byMethod", out var byMethodEl)
            || !TryParsePaymentMethodBreakdown(byMethodEl, out var globalByMethod)
            || globalByMethod!.Sum() != totalMxn
            || !dataEl.TryGetProperty("bySpecialist", out var bySpecEl)
            || bySpecEl.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        if (!TryParseSpecialistPayments(bySpecEl, out var specialists, out var summedCount, out var summedMxn, out var summedByMethod))
        {
            return false;
        }

        if (summedCount != paymentCount || summedMxn != totalMxn || summedByMethod != globalByMethod)
        {
            return false;
        }

        data = new RecordedPaymentsDataDto(totalMxn, paymentCount, globalByMethod, specialists);
        return true;
    }

    private static bool TryParseSpecialistPayments(
        JsonElement bySpecEl,
        out List<SpecialistPaymentMetricsDto> specialists,
        out long summedCount,
        out decimal summedMxn,
        out PaymentMethodBreakdownDto? summedByMethod)
    {
        specialists = [];
        summedCount = 0;
        summedMxn = 0m;
        summedByMethod = null;
        var seen = new HashSet<Guid>();
        decimal ef = 0m, ta = 0m, tr = 0m;

        foreach (var item in bySpecEl.EnumerateArray())
        {
            if (!ProviderJsonHelper.HasUniquePropertyNames(item)
                || !ProviderJsonHelper.TryReadRequiredGuid(item, "specialistId", out var specialistId)
                || !seen.Add(specialistId)
                || !ProviderJsonHelper.TryReadNonNegativeInt64(item, "paymentCount", out var count)
                || !ProviderJsonHelper.TryReadNonNegativeDecimal(item, "totalMxn", out var total)
                || !item.TryGetProperty("byMethod", out var methodEl)
                || !TryParsePaymentMethodBreakdown(methodEl, out var breakdown)
                || breakdown!.Sum() != total)
            {
                return false;
            }

            try
            {
                checked
                {
                    summedCount += count;
                    summedMxn += total;
                    ef += breakdown.Efectivo;
                    ta += breakdown.Tarjeta;
                    tr += breakdown.Transferencia;
                }
            }
            catch (OverflowException)
            {
                return false;
            }

            specialists.Add(new SpecialistPaymentMetricsDto(specialistId, count, total, breakdown));
        }

        summedByMethod = new PaymentMethodBreakdownDto(ef, ta, tr);
        return true;
    }

    private static bool TryParsePaymentMethodBreakdown(JsonElement el, out PaymentMethodBreakdownDto? breakdown)
    {
        breakdown = null;
        if (!ProviderJsonHelper.HasUniquePropertyNames(el))
        {
            return false;
        }

        // Billing emits lowercase JSON property names. Preserve the earlier uppercase envelope.
        var lowercase = el.TryGetProperty("efectivo", out _);
        if (!ProviderJsonHelper.TryReadNonNegativeDecimal(el, lowercase ? "efectivo" : "EFECTIVO", out var efectivo)
            || !ProviderJsonHelper.TryReadNonNegativeDecimal(el, lowercase ? "tarjeta" : "TARJETA", out var tarjeta)
            || !ProviderJsonHelper.TryReadNonNegativeDecimal(el, lowercase ? "transferencia" : "TRANSFERENCIA", out var transferencia))
        {
            return false;
        }

        breakdown = new PaymentMethodBreakdownDto(efectivo, tarjeta, transferencia);
        return true;
    }

    private static bool TryParseCutsData(JsonElement dataEl, out CutsStatusDataDto? data)
    {
        data = null;
        if (!ProviderJsonHelper.HasUniquePropertyNames(dataEl)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataEl, "totalCuts", out var totalCuts)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataEl, "preparadoCount", out var preparadoCount)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataEl, "observadoCount", out var observadoCount)
            || !ProviderJsonHelper.TryReadNonNegativeInt64(dataEl, "confirmadoCount", out var confirmadoCount)
            || !ProviderJsonHelper.TryReadNonNegativeDecimal(dataEl, "confirmedAmountMxn", out var confirmedAmount)
            || !ProviderJsonHelper.TryReadNonNegativeDecimal(dataEl, "observedAmountMxn", out var observedAmount)
            || !ProviderJsonHelper.TryReadNonNegativeDecimal(dataEl, "preparadoAmountMxn", out var preparadoAmount))
        {
            return false;
        }

        try
        {
            if (checked(preparadoCount + observadoCount + confirmadoCount) != totalCuts)
            {
                return false;
            }
        }
        catch (OverflowException)
        {
            return false;
        }

        data = new CutsStatusDataDto(
            totalCuts,
            preparadoCount,
            observadoCount,
            confirmadoCount,
            confirmedAmount,
            observedAmount,
            preparadoAmount);
        return true;
    }
}
