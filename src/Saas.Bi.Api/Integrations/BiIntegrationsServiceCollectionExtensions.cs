using Saas.Bi.Api.Configuration;
using Saas.Bi.Api.Integrations.Agenda;
using Saas.Bi.Api.Integrations.Billing;
using Saas.Bi.Api.Integrations.Clinical;
using Saas.Bi.Api.Integrations.Documents;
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
        var agendaUri = ProviderEndpointValidator.ValidateAndCreateUri(
            providersOptions.Agenda,
            AgendaMetricsClient.ProviderName);
        var documentsUri = ProviderEndpointValidator.ValidateAndCreateUri(
            providersOptions.Documents,
            DocumentsMetricsClient.ProviderName);
        var clinicalUri = ProviderEndpointValidator.ValidateAndCreateUri(
            providersOptions.Clinical,
            ClinicalMetricsClient.ProviderName);
        var billingUri = ProviderEndpointValidator.ValidateAndCreateUri(
            providersOptions.Billing,
            BillingMetricsClient.ProviderName);

        services.AddOptions<ProvidersOptions>()
            .Bind(configuration.GetSection(ProvidersOptions.SectionName));

        // Single integral timeout budget is enforced per-operation in ProviderHttpHelper.
        RegisterTypedClient<IIdentityAuthorizationClient, IdentityAuthorizationClient>(services, identityUri);
        RegisterTypedClient<IIdentityMetricsClient, IdentityMetricsClient>(services, identityUri);
        RegisterTypedClient<IPlatformTenantsClient, PlatformTenantsClient>(services, platformUri);
        RegisterTypedClient<IAgendaMetricsClient, AgendaMetricsClient>(services, agendaUri);
        RegisterTypedClient<IDocumentsMetricsClient, DocumentsMetricsClient>(services, documentsUri);
        RegisterTypedClient<IClinicalMetricsClient, ClinicalMetricsClient>(services, clinicalUri);
        RegisterTypedClient<IBillingMetricsClient, BillingMetricsClient>(services, billingUri);

        return services;
    }

    private static void RegisterTypedClient<TClient, TImplementation>(
        IServiceCollection services,
        Uri baseAddress)
        where TClient : class
        where TImplementation : class, TClient
    {
        services.AddHttpClient<TClient, TImplementation>(client =>
        {
            client.BaseAddress = baseAddress;
            client.Timeout = Timeout.InfiniteTimeSpan;
        }).ConfigurePrimaryHttpMessageHandler(ProviderHttpHelper.CreateSecurePrimaryHandler);
    }
}
