using Saas.Bi.Api.Integrations.Platform;

namespace Saas.Bi.Api.Integrations.Identity;

public interface IIdentityMetricsClient
{
    Task<ProviderFetchResult<IdentityEnabledAccountsEnvelopeDto>> GetEnabledAccountsByTenantAsync(
        string bearerToken,
        CancellationToken cancellationToken);
}
