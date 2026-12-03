using Saas.Bi.Api.Composition;

namespace Saas.Bi.Api.Features.PlatformDashboard;

public static class PlatformDashboardKpiKeys
{
    public const string TenantsByOperationalState = "platform.tenants_by_operational_state";
    public const string PlanOccupancy = "bi.plan_occupancy";
    public const string AppointmentsActivity = "agenda.platform_appointments_activity";
    public const string DocumentConsumption = "documents.platform_consumption";
}

public sealed record DashboardPeriodResponse(
    string FromDateGmt6,
    string ToDateGmt6);

public sealed record PlatformDashboardResponse(
    string EvaluatedAtGmt6,
    DashboardPeriodResponse? Period,
    IReadOnlyList<KpiEnvelope> Indicators);

public sealed record OperationalStateCountResponse(
    string OperationalState,
    long Count);

public sealed record TenantsByStateKpiData(
    long TotalTenants,
    IReadOnlyList<OperationalStateCountResponse> ByOperationalState);

public sealed record PlanOccupancyItemResponse(
    Guid PlanId,
    string PlanCode,
    string PlanName,
    int EligibleClinics,
    long EnabledAccounts,
    long EffectiveCapacity,
    decimal OccupancyPercentage);

public sealed record PlanOccupancyKpiData(
    int EligibleClinics,
    long EnabledAccounts,
    long EffectiveCapacity,
    decimal OccupancyPercentage,
    IReadOnlyList<PlanOccupancyItemResponse> ByPlan);

public sealed record AppointmentStatusBreakdownResponse(
    long Programada,
    long Confirmada,
    long EnCurso,
    long Completada,
    long Cancelada,
    long NoAsistio);

public sealed record TenantAppointmentActivityResponse(
    Guid TenantId,
    string? TenantName,
    long Total,
    AppointmentStatusBreakdownResponse ByStatus);

public sealed record PlatformAppointmentsActivityKpiData(
    long Total,
    AppointmentStatusBreakdownResponse ByStatus,
    IReadOnlyList<TenantAppointmentActivityResponse> ByTenant);

public sealed record TenantDocumentConsumptionResponse(
    Guid TenantId,
    string? TenantName,
    long TotalDocuments,
    long TotalSizeKb);

public sealed record PlatformDocumentConsumptionKpiData(
    long TotalDocuments,
    long TotalSizeKb,
    IReadOnlyList<TenantDocumentConsumptionResponse> ByTenant);
