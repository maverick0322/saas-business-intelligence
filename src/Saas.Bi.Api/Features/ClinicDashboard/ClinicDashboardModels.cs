using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Features.PlatformDashboard;

namespace Saas.Bi.Api.Features.ClinicDashboard;

public static class ClinicDashboardKpiKeys
{
    public const string ClinicActivity = "agenda.clinic_activity";
    public const string CompletedEncounters = "clinical.completed_encounters";
    public const string ClinicPayments = "billing.clinic_payments";
    public const string ClinicCuts = "billing.clinic_cuts";
    public const string OperatingRoomsUsage = "agenda.operating_rooms_usage";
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

public sealed record OperatingRoomStatusBreakdownResponse(
    long PendienteConfirmacion,
    long Confirmada,
    long Rechazada,
    long Cancelada,
    long Completada);

public sealed record OperatingRoomUsageByRoomResponse(
    Guid OperatingRoomId,
    string RoomCode,
    string RoomName,
    bool Active,
    long TotalReservations,
    long ConfirmedCount,
    long CompletedCount,
    long PendingCount,
    long RejectedCount,
    long CancelledCount,
    decimal ConfirmedHours,
    decimal UtilizationRatePct);

public sealed record ClinicOperatingRoomUsageKpiData(
    long TotalOperatingRooms,
    long ActiveOperatingRooms,
    long TotalReservations,
    OperatingRoomStatusBreakdownResponse ByStatus,
    decimal ConfirmedHours,
    decimal PendingHours,
    IReadOnlyList<OperatingRoomUsageByRoomResponse> ByRoom);
