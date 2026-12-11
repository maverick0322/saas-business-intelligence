using System.Globalization;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Features.PlatformDashboard;
using Saas.Bi.Api.Integrations.Agenda;
using Saas.Bi.Api.Integrations.Billing;
using Saas.Bi.Api.Integrations.Clinical;
using Saas.Bi.Api.Integrations.Identity;
using Saas.Bi.Api.Integrations.Platform;
using Saas.Bi.Api.Security;

namespace Saas.Bi.Api.Features.ClinicDashboard;

public sealed record ClinicDashboardQueryResult(
    bool IsAuthorized,
    EffectiveAuthorizationOutcome AuthorizationOutcome,
    string ErrorCode,
    ClinicDashboardResponse? Response);

public sealed class ClinicDashboardService(
    BiDashboardCoordinator coordinator,
    IAgendaMetricsClient agendaClient,
    IClinicalMetricsClient clinicalClient,
    IBillingMetricsClient billingClient)
{
    private readonly BiDashboardCoordinator _coordinator = coordinator;
    private readonly IAgendaMetricsClient _agendaClient = agendaClient;
    private readonly IClinicalMetricsClient _clinicalClient = clinicalClient;
    private readonly IBillingMetricsClient _billingClient = billingClient;

    public async Task<ClinicDashboardQueryResult> GetDashboardAsync(
        BiActorContext actor,
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);

        var tasks = new List<KpiFetchTask>
        {
            new(ClinicDashboardKpiKeys.ClinicActivity, (token, ct) =>
                FetchClinicActivityAsync(token, period, ct)),
            new(ClinicDashboardKpiKeys.CompletedEncounters, (token, ct) =>
                FetchCompletedEncountersAsync(token, period, ct)),
            new(ClinicDashboardKpiKeys.ClinicPayments, (token, ct) =>
                FetchClinicPaymentsAsync(token, period, ct)),
            new(ClinicDashboardKpiKeys.ClinicCuts, (token, ct) =>
                FetchClinicCutsAsync(token, period, ct)),
            new(ClinicDashboardKpiKeys.OperatingRoomsUsage, (token, ct) =>
                FetchClinicOperatingRoomsUsageAsync(token, period, ct))
        };

        var coordination = await _coordinator.CoordinateAsync(actor, bearerToken, tasks, cancellationToken);
        if (!coordination.IsAuthorized)
        {
            return new ClinicDashboardQueryResult(
                false,
                coordination.AuthorizationOutcome,
                coordination.ErrorCode,
                null);
        }

        var periodResponse = period is null
            ? null
            : new DashboardPeriodResponse(
                period.FromDateGmt6.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                period.ToDateGmt6.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        var response = new ClinicDashboardResponse(
            coordination.EvaluatedAtGmt6,
            periodResponse,
            coordination.Indicators);

        return new ClinicDashboardQueryResult(
            true,
            EffectiveAuthorizationOutcome.Authorized,
            string.Empty,
            response);
    }

    private async Task<KpiTaskResult> FetchClinicActivityAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        var result = await _agendaClient.GetClinicActivityAsync(bearerToken, period, cancellationToken);
        if (result.Outcome == ProviderFetchOutcome.SecurityRejected)
        {
            return KpiTaskResult.SecurityRejected(result.ErrorCode);
        }

        if (!result.IsSuccess || result.Data is null)
        {
            return KpiTaskResult.Unavailable(result.ErrorCode);
        }

        var envelope = result.Data;
        if (!string.Equals(envelope.Status, KpiStatus.Available, StringComparison.Ordinal) || envelope.Data is null)
        {
            return string.Equals(envelope.Status, KpiStatus.NotApplicable, StringComparison.Ordinal)
                ? KpiTaskResult.NotApplicable()
                : KpiTaskResult.Unavailable();
        }

        var s = envelope.Data.ByStatus;
        return KpiTaskResult.Available(new ClinicActivityKpiData(
            envelope.Data.Total,
            new AppointmentStatusBreakdownResponse(
                s.Programada, s.Confirmada, s.EnCurso, s.Completada, s.Cancelada, s.NoAsistio)));
    }

    private async Task<KpiTaskResult> FetchCompletedEncountersAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        var result = await _clinicalClient.GetClinicEncountersAsync(bearerToken, period, cancellationToken);
        if (result.Outcome == ProviderFetchOutcome.SecurityRejected)
        {
            return KpiTaskResult.SecurityRejected(result.ErrorCode);
        }

        if (!result.IsSuccess || result.Data is null)
        {
            return KpiTaskResult.Unavailable(result.ErrorCode);
        }

        var envelope = result.Data;
        if (!string.Equals(envelope.Status, KpiStatus.Available, StringComparison.Ordinal) || envelope.Data is null)
        {
            return string.Equals(envelope.Status, KpiStatus.NotApplicable, StringComparison.Ordinal)
                ? KpiTaskResult.NotApplicable()
                : KpiTaskResult.Unavailable();
        }

        return KpiTaskResult.Available(new ClinicCompletedEncountersKpiData(
            envelope.Data.CompletedEncounters,
            envelope.Data.BySpecialist
                .Select(s => new SpecialistCompletedEncountersResponse(s.SpecialistId, s.CompletedEncounters))
                .ToArray()));
    }

    private async Task<KpiTaskResult> FetchClinicPaymentsAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        var result = await _billingClient.GetClinicPaymentsAsync(bearerToken, period, cancellationToken);
        if (result.Outcome == ProviderFetchOutcome.SecurityRejected)
        {
            return KpiTaskResult.SecurityRejected(result.ErrorCode);
        }

        if (!result.IsSuccess || result.Data is null)
        {
            return KpiTaskResult.Unavailable(result.ErrorCode);
        }

        var envelope = result.Data;
        if (!string.Equals(envelope.Status, KpiStatus.Available, StringComparison.Ordinal) || envelope.Data is null)
        {
            return string.Equals(envelope.Status, KpiStatus.NotApplicable, StringComparison.Ordinal)
                ? KpiTaskResult.NotApplicable()
                : KpiTaskResult.Unavailable();
        }

        var d = envelope.Data;
        return KpiTaskResult.Available(new ClinicPaymentsKpiData(
            d.TotalMxn,
            d.PaymentCount,
            MapPaymentMethods(d.ByMethod),
            d.BySpecialist
                .Select(s => new SpecialistPaymentMetricsResponse(
                    s.SpecialistId,
                    s.PaymentCount,
                    s.TotalMxn,
                    MapPaymentMethods(s.ByMethod)))
                .ToArray()));
    }

    private async Task<KpiTaskResult> FetchClinicCutsAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        var result = await _billingClient.GetClinicCutsAsync(bearerToken, period, cancellationToken);
        if (result.Outcome == ProviderFetchOutcome.SecurityRejected)
        {
            return KpiTaskResult.SecurityRejected(result.ErrorCode);
        }

        if (!result.IsSuccess || result.Data is null)
        {
            return KpiTaskResult.Unavailable(result.ErrorCode);
        }

        var envelope = result.Data;
        if (!string.Equals(envelope.Status, KpiStatus.Available, StringComparison.Ordinal) || envelope.Data is null)
        {
            return string.Equals(envelope.Status, KpiStatus.NotApplicable, StringComparison.Ordinal)
                ? KpiTaskResult.NotApplicable()
                : KpiTaskResult.Unavailable();
        }

        var d = envelope.Data;
        return KpiTaskResult.Available(new ClinicCutsKpiData(
            d.TotalCuts,
            d.PreparadoCount,
            d.ObservadoCount,
            d.ConfirmadoCount,
            d.ConfirmedAmountMxn,
            d.ObservedAmountMxn,
            d.PreparadoAmountMxn));
    }

    private async Task<KpiTaskResult> FetchClinicOperatingRoomsUsageAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        var result = await _agendaClient.GetClinicOperatingRoomsUsageAsync(bearerToken, period, cancellationToken);
        if (result.Outcome == ProviderFetchOutcome.SecurityRejected)
        {
            return KpiTaskResult.SecurityRejected(result.ErrorCode);
        }

        if (!result.IsSuccess || result.Data is null)
        {
            return KpiTaskResult.Unavailable(result.ErrorCode);
        }

        var envelope = result.Data;
        if (!string.Equals(envelope.Status, KpiStatus.Available, StringComparison.Ordinal) || envelope.Data is null)
        {
            return string.Equals(envelope.Status, KpiStatus.NotApplicable, StringComparison.Ordinal)
                ? KpiTaskResult.NotApplicable()
                : KpiTaskResult.Unavailable();
        }

        var d = envelope.Data;
        var s = d.ByStatus;
        return KpiTaskResult.Available(new ClinicOperatingRoomUsageKpiData(
            d.TotalOperatingRooms,
            d.ActiveOperatingRooms,
            d.TotalReservations,
            new OperatingRoomStatusBreakdownResponse(
                s.PendienteConfirmacion, s.Confirmada, s.Rechazada, s.Cancelada, s.Completada),
            d.ConfirmedHours,
            d.PendingHours,
            d.ByRoom
                .Select(r => new OperatingRoomUsageByRoomResponse(
                    r.OperatingRoomId,
                    r.RoomCode,
                    r.RoomName,
                    r.Active,
                    r.TotalReservations,
                    r.ConfirmedCount,
                    r.CompletedCount,
                    r.PendingCount,
                    r.RejectedCount,
                    r.CancelledCount,
                    r.ConfirmedHours,
                    r.UtilizationRatePct))
                .ToArray()));
    }

    private static PaymentMethodBreakdownResponse MapPaymentMethods(PaymentMethodBreakdownDto dto) =>
        new(dto.Efectivo, dto.Tarjeta, dto.Transferencia);
}
