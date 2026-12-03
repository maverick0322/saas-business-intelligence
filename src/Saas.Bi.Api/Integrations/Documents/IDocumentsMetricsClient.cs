using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Integrations.Platform;

namespace Saas.Bi.Api.Integrations.Documents;

public interface IDocumentsMetricsClient
{
    Task<ProviderFetchResult<DocumentsPlatformConsumptionEnvelopeDto>> GetPlatformConsumptionAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken);
}
