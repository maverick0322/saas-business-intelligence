using System.Globalization;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Integrations;
using Saas.Bi.Api.Integrations.Agenda;
using Saas.Bi.Api.Integrations.Documents;
using Saas.Bi.Api.Integrations.Identity;
using Saas.Bi.Api.Integrations.Platform;
using Saas.Bi.Api.Security;

namespace Saas.Bi.Api.Features.PlatformDashboard;

public sealed record PlatformDashboardQueryResult(
    bool IsAuthorized,
    EffectiveAuthorizationOutcome AuthorizationOutcome,
    string ErrorCode,
    PlatformDashboardResponse? Response);

public sealed class PlatformDashboardService(
    BiDashboardCoordinator coordinator,
    IPlatformTenantsClient platformClient,
    IIdentityMetricsClient identityMetricsClient,
    IAgendaMetricsClient agendaClient,
    IDocumentsMetricsClient documentsClient)
{
    private const int MaxConcurrentMetricCalls = 4;

    private readonly BiDashboardCoordinator _coordinator = coordinator;
    private readonly IPlatformTenantsClient _platformClient = platformClient;
    private readonly IIdentityMetricsClient _identityMetricsClient = identityMetricsClient;
    private readonly IAgendaMetricsClient _agendaClient = agendaClient;
    private readonly IDocumentsMetricsClient _documentsClient = documentsClient;

    public async Task<PlatformDashboardQueryResult> GetDashboardAsync(
        BiActorContext actor,
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentException.ThrowIfNullOrWhiteSpace(bearerToken);

        using var concurrencyGate = new SemaphoreSlim(MaxConcurrentMetricCalls, MaxConcurrentMetricCalls);
        var sharedCapacity = new Lazy<Task<ProviderFetchResult<PlatformContractedCapacityEnvelopeDto>>>(
            () => ExecuteBoundedAsync(
                concurrencyGate,
                () => _platformClient.GetContractedCapacityAsync(bearerToken, cancellationToken),
                cancellationToken),
            LazyThreadSafetyMode.ExecutionAndPublication);

        var tasks = new List<KpiFetchTask>
        {
            new(PlatformDashboardKpiKeys.TenantsByOperationalState, (token, ct) =>
                FetchTenantsByStateAsync(concurrencyGate, token, ct)),
            new(PlatformDashboardKpiKeys.PlanOccupancy, (token, ct) =>
                FetchPlanOccupancyAsync(concurrencyGate, sharedCapacity, token, ct)),
            new(PlatformDashboardKpiKeys.AppointmentsActivity, (token, ct) =>
                FetchAppointmentsActivityAsync(concurrencyGate, sharedCapacity, token, period, ct)),
            new(PlatformDashboardKpiKeys.DocumentConsumption, (token, ct) =>
                FetchDocumentConsumptionAsync(concurrencyGate, sharedCapacity, token, period, ct))
        };

        var coordination = await _coordinator.CoordinateAsync(actor, bearerToken, tasks, cancellationToken);
        if (!coordination.IsAuthorized)
        {
            return new PlatformDashboardQueryResult(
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

        var response = new PlatformDashboardResponse(
            coordination.EvaluatedAtGmt6,
            periodResponse,
            coordination.Indicators);

        return new PlatformDashboardQueryResult(
            true,
            EffectiveAuthorizationOutcome.Authorized,
            string.Empty,
            response);
    }

    private async Task<KpiTaskResult> FetchTenantsByStateAsync(
        SemaphoreSlim gate,
        string bearerToken,
        CancellationToken cancellationToken)
    {
        var result = await ExecuteBoundedAsync(
            gate,
            () => _platformClient.GetTenantsByOperationalStateAsync(bearerToken, cancellationToken),
            cancellationToken);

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

        var data = new TenantsByStateKpiData(
            envelope.Data.TotalTenants,
            envelope.Data.ByOperationalState
                .Select(x => new OperationalStateCountResponse(x.OperationalState, x.Count))
                .ToArray());

        return KpiTaskResult.Available(data);
    }

    private async Task<KpiTaskResult> FetchPlanOccupancyAsync(
        SemaphoreSlim gate,
        Lazy<Task<ProviderFetchResult<PlatformContractedCapacityEnvelopeDto>>> sharedCapacity,
        string bearerToken,
        CancellationToken cancellationToken)
    {
        var capacityTask = sharedCapacity.Value;
        var identityTask = ExecuteBoundedAsync(
            gate,
            () => _identityMetricsClient.GetEnabledAccountsByTenantAsync(bearerToken, cancellationToken),
            cancellationToken);

        await Task.WhenAll(capacityTask, identityTask);

        var capacityResult = capacityTask.Result;
        var identityResult = identityTask.Result;

        if (capacityResult.Outcome == ProviderFetchOutcome.SecurityRejected
            || identityResult.Outcome == ProviderFetchOutcome.SecurityRejected)
        {
            return KpiTaskResult.SecurityRejected();
        }

        if (!capacityResult.IsSuccess
            || capacityResult.Data is null
            || !string.Equals(capacityResult.Data.Status, KpiStatus.Available, StringComparison.Ordinal)
            || capacityResult.Data.Data is null)
        {
            return KpiTaskResult.Unavailable(capacityResult.ErrorCode);
        }

        if (!identityResult.IsSuccess || identityResult.Data is null)
        {
            return KpiTaskResult.Unavailable(identityResult.ErrorCode);
        }

        return PlanOccupancyCalculator.Calculate(capacityResult.Data.Data, identityResult.Data);
    }

    private async Task<KpiTaskResult> FetchAppointmentsActivityAsync(
        SemaphoreSlim gate,
        Lazy<Task<ProviderFetchResult<PlatformContractedCapacityEnvelopeDto>>> sharedCapacity,
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        var capacityTask = sharedCapacity.Value;
        var agendaTask = ExecuteBoundedAsync(
            gate,
            () => _agendaClient.GetPlatformActivityAsync(bearerToken, period, cancellationToken),
            cancellationToken);

        await Task.WhenAll(capacityTask, agendaTask);

        var capacityResult = capacityTask.Result;
        var agendaResult = agendaTask.Result;

        if (capacityResult.Outcome == ProviderFetchOutcome.SecurityRejected
            || agendaResult.Outcome == ProviderFetchOutcome.SecurityRejected)
        {
            return KpiTaskResult.SecurityRejected();
        }

        if (!TryGetCatalog(capacityResult, out var knownTenants, out var requiredTenants, out var tenantNames))
        {
            return KpiTaskResult.Unavailable(capacityResult.ErrorCode);
        }

        if (!agendaResult.IsSuccess
            || agendaResult.Data is null
            || !string.Equals(agendaResult.Data.Status, KpiStatus.Available, StringComparison.Ordinal)
            || agendaResult.Data.Data is null)
        {
            return KpiTaskResult.Unavailable(agendaResult.ErrorCode);
        }

        var agendaData = agendaResult.Data.Data;
        var dataTenantIds = agendaData.ByTenant.Select(t => t.TenantId).ToArray();
        if (!ProviderCoverageValidator.IsAvailableCoverageValid(
                agendaResult.Data.Coverage,
                dataTenantIds,
                knownTenants,
                requiredTenants))
        {
            return KpiTaskResult.Unavailable(BiErrorCodes.AgendaIncompatiblePayload);
        }

        var response = new PlatformAppointmentsActivityKpiData(
            agendaData.Total,
            MapStatusBreakdown(agendaData.ByStatus),
            agendaData.ByTenant
                .Select(t => new TenantAppointmentActivityResponse(
                    t.TenantId,
                    tenantNames.GetValueOrDefault(t.TenantId),
                    t.Total,
                    MapStatusBreakdown(t.ByStatus)))
                .ToArray());

        return KpiTaskResult.Available(response);
    }

    private async Task<KpiTaskResult> FetchDocumentConsumptionAsync(
        SemaphoreSlim gate,
        Lazy<Task<ProviderFetchResult<PlatformContractedCapacityEnvelopeDto>>> sharedCapacity,
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken)
    {
        var capacityTask = sharedCapacity.Value;
        var docsTask = ExecuteBoundedAsync(
            gate,
            () => _documentsClient.GetPlatformConsumptionAsync(bearerToken, period, cancellationToken),
            cancellationToken);

        await Task.WhenAll(capacityTask, docsTask);

        var capacityResult = capacityTask.Result;
        var docsResult = docsTask.Result;

        if (capacityResult.Outcome == ProviderFetchOutcome.SecurityRejected
            || docsResult.Outcome == ProviderFetchOutcome.SecurityRejected)
        {
            return KpiTaskResult.SecurityRejected();
        }

        if (!TryGetCatalog(capacityResult, out var knownTenants, out var requiredTenants, out var tenantNames))
        {
            return KpiTaskResult.Unavailable(capacityResult.ErrorCode);
        }

        if (!docsResult.IsSuccess
            || docsResult.Data is null
            || !string.Equals(docsResult.Data.Status, KpiStatus.Available, StringComparison.Ordinal)
            || docsResult.Data.Data is null)
        {
            return KpiTaskResult.Unavailable(docsResult.ErrorCode);
        }

        var docsData = docsResult.Data.Data;
        var dataTenantIds = docsData.ByTenant.Select(t => t.TenantId).ToArray();
        if (!ProviderCoverageValidator.IsAvailableCoverageValid(
                docsResult.Data.Coverage,
                dataTenantIds,
                knownTenants,
                requiredTenants))
        {
            return KpiTaskResult.Unavailable(BiErrorCodes.DocumentsIncompatiblePayload);
        }

        var response = new PlatformDocumentConsumptionKpiData(
            docsData.TotalDocuments,
            docsData.TotalSizeKb,
            docsData.ByTenant
                .Select(t => new TenantDocumentConsumptionResponse(
                    t.TenantId,
                    tenantNames.GetValueOrDefault(t.TenantId),
                    t.TotalDocuments,
                    t.TotalSizeKb))
                .ToArray());

        return KpiTaskResult.Available(response);
    }

    private static bool TryGetCatalog(
        ProviderFetchResult<PlatformContractedCapacityEnvelopeDto> capacityResult,
        out HashSet<Guid> knownTenants,
        out HashSet<Guid> requiredTenants,
        out Dictionary<Guid, string> tenantNames)
    {
        knownTenants = [];
        requiredTenants = [];
        tenantNames = [];

        if (!capacityResult.IsSuccess
            || capacityResult.Data is null
            || !string.Equals(capacityResult.Data.Status, KpiStatus.Available, StringComparison.Ordinal)
            || capacityResult.Data.Data is null)
        {
            return false;
        }

        foreach (var tenant in capacityResult.Data.Data.Tenants)
        {
            knownTenants.Add(tenant.TenantId);
            if (!string.Equals(tenant.OperationalState, "PENDIENTE_ADMIN", StringComparison.Ordinal))
            {
                requiredTenants.Add(tenant.TenantId);
            }

            tenantNames[tenant.TenantId] = tenant.Name;
        }

        return true;
    }

    private static AppointmentStatusBreakdownResponse MapStatusBreakdown(AgendaStatusBreakdownDto dto) =>
        new(dto.Programada, dto.Confirmada, dto.EnCurso, dto.Completada, dto.Cancelada, dto.NoAsistio);

    private static async Task<T> ExecuteBoundedAsync<T>(
        SemaphoreSlim gate,
        Func<Task<T>> operation,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            return await operation();
        }
        finally
        {
            gate.Release();
        }
    }
}
