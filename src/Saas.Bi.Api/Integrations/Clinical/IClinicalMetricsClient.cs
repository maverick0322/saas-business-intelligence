using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Integrations.Platform;

namespace Saas.Bi.Api.Integrations.Clinical;

public interface IClinicalMetricsClient
{
    Task<ProviderFetchResult<ClinicEncountersEnvelopeDto>> GetClinicEncountersAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken);
}
