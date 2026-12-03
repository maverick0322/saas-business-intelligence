using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Features.PlatformDashboard;

namespace Saas.Bi.Api.Features.ClinicDashboard;

public static class ClinicDashboardKpiKeys
{
    public const string ClinicActivity = "agenda.clinic_activity";
    public const string CompletedEncounters = "clinical.completed_encounters";
    public const string ClinicPayments = "billing.clinic_payments";
    public const string ClinicCuts = "billing.clinic_cuts";
}

public sealed record ClinicDashboardResponse(
    string EvaluatedAtGmt6,
    DashboardPeriodResponse? Period,
    IReadOnlyList<KpiEnvelope> Indicators);

public sealed record ClinicActivityKpiData(
    long Total,
    AppointmentStatusBreakdownResponse ByStatus);

public sealed record SpecialistCompletedEncountersResponse(
    Guid SpecialistId,
    long CompletedEncounters);

public sealed record ClinicCompletedEncountersKpiData(
    long CompletedEncounters,
    IReadOnlyList<SpecialistCompletedEncountersResponse> BySpecialist);

public sealed record PaymentMethodBreakdownResponse(
    decimal Efectivo,
    decimal Tarjeta,
    decimal Transferencia);

public sealed record SpecialistPaymentMetricsResponse(
    Guid SpecialistId,
    long PaymentCount,
    decimal TotalMxn,
    PaymentMethodBreakdownResponse ByMethod);

public sealed record ClinicPaymentsKpiData(
    decimal TotalMxn,
    long PaymentCount,
    PaymentMethodBreakdownResponse ByMethod,
    IReadOnlyList<SpecialistPaymentMetricsResponse> BySpecialist);

public sealed record ClinicCutsKpiData(
    long TotalCuts,
    long PreparadoCount,
    long ObservadoCount,
    long ConfirmadoCount,
    decimal ConfirmedAmountMxn,
    decimal ObservedAmountMxn,
    decimal PreparadoAmountMxn);
