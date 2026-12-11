using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Integrations.Platform;

namespace Saas.Bi.Api.Integrations.Agenda;

public interface IAgendaMetricsClient
{
    Task<ProviderFetchResult<AgendaPlatformActivityEnvelopeDto>> GetPlatformActivityAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken);

    Task<ProviderFetchResult<AgendaClinicActivityEnvelopeDto>> GetClinicActivityAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken);

    Task<ProviderFetchResult<AgendaOperatingRoomsEnvelopeDto>> GetClinicOperatingRoomsUsageAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken);
}
