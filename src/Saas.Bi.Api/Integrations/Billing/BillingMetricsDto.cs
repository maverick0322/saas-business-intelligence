namespace Saas.Bi.Api.Integrations.Billing;

public sealed record PaymentMethodBreakdownDto(
    decimal Efectivo,
    decimal Tarjeta,
    decimal Transferencia)
{
    public decimal Sum() => Efectivo + Tarjeta + Transferencia;
}

public sealed record SpecialistPaymentMetricsDto(
    Guid SpecialistId,
    long PaymentCount,
    decimal TotalMxn,
    PaymentMethodBreakdownDto ByMethod);

public sealed record RecordedPaymentsDataDto(
    decimal TotalMxn,
    long PaymentCount,
    PaymentMethodBreakdownDto ByMethod,
    IReadOnlyList<SpecialistPaymentMetricsDto> BySpecialist);

public sealed record CutsStatusDataDto(
    long TotalCuts,
    long PreparadoCount,
    long ObservadoCount,
    long ConfirmadoCount,
    decimal ConfirmedAmountMxn,
    decimal ObservedAmountMxn,
    decimal PreparadoAmountMxn);

public sealed record BillingKpiEnvelopeDto<TData>(
    string KpiKey,
    string Status,
    TData? Data,
    string EvaluatedAtGmt6,
    string? PeriodStartGmt6,
    string? PeriodEndGmt6,
    string? Reason);
