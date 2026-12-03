using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Integrations.Platform;

namespace Saas.Bi.Api.Integrations.Billing;

public interface IBillingMetricsClient
{
    Task<ProviderFetchResult<BillingKpiEnvelopeDto<RecordedPaymentsDataDto>>> GetClinicPaymentsAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken);

    Task<ProviderFetchResult<BillingKpiEnvelopeDto<CutsStatusDataDto>>> GetClinicCutsAsync(
        string bearerToken,
        DashboardPeriod? period,
        CancellationToken cancellationToken);
}
