using Saas.Bi.Api.Configuration;
using Saas.Bi.Api.Integrations.Identity;
using Saas.Bi.Api.Integrations.Platform;

namespace Saas.Bi.Api.Integrations;

internal static class BiIntegrationsServiceCollectionExtensions
{
    public static IServiceCollection AddBiIntegrations(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var providersOptions = new ProvidersOptions();
        configuration.GetSection(ProvidersOptions.SectionName).Bind(providersOptions);

        var identityUri = ProviderEndpointValidator.ValidateAndCreateUri(
            providersOptions.Identity,
            IdentityAuthorizationClient.ProviderName);
        var platformUri = ProviderEndpointValidator.ValidateAndCreateUri(
            providersOptions.Platform,
            PlatformTenantsClient.ProviderName);

        services.AddOptions<ProvidersOptions>()
            .Bind(configuration.GetSection(ProvidersOptions.SectionName));

        // Single integral timeout budget is enforced per-operation in ProviderHttpHelper.
        services.AddHttpClient<IIdentityAuthorizationClient, IdentityAuthorizationClient>(client =>
        {
            client.BaseAddress = identityUri;
            client.Timeout = Timeout.InfiniteTimeSpan;
        }).ConfigurePrimaryHttpMessageHandler(ProviderHttpHelper.CreateSecurePrimaryHandler);

        services.AddHttpClient<IPlatformTenantsClient, PlatformTenantsClient>(client =>
        {
            client.BaseAddress = platformUri;
            client.Timeout = Timeout.InfiniteTimeSpan;
        }).ConfigurePrimaryHttpMessageHandler(ProviderHttpHelper.CreateSecurePrimaryHandler);

        return services;
    }
}
