using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Configuration;
using Saas.Bi.Api.Integrations.Agenda;
using Saas.Bi.Api.Integrations.Documents;
using Saas.Bi.Api.Integrations.Identity;
using Saas.Bi.Api.Integrations.Platform;
using Xunit;

namespace Saas.Bi.IntegrationTests;

public sealed class PlatformDashboardClientsTests
{
    private static readonly Guid T1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid T2 = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid PlanA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    [Fact]
    public async Task Platform_ContractedCapacity_Parses_Valid_Envelope_And_Rejects_Inconsistent_Totals()
    {
        var validJson = $$"""
        {
          "kpiKey": "platform.contracted_capacity",
          "status": "AVAILABLE",
          "data": {
            "totalTenants": 1,
            "tenantsWithPlan": 1,
            "tenantsWithoutPlan": 0,
            "tenantsWithApplicableQuota": 1,
            "tenantsWithoutApplicableQuota": 0,
            "totalEffectiveMaxActiveAccounts": 10,
            "byPlan": [{
              "planId": "{{PlanA}}",
              "planCode": "PRO",
              "planName": "Plan Pro",
              "planMaxActiveAccounts": 20,
              "tenantCount": 1,
              "totalEffectiveMaxActiveAccounts": 10
            }],
            "tenants": [{
              "tenantId": "{{T1}}",
              "publicId": "clinica-uno",
              "name": "Clínica Uno",
              "operationalState": "ACTIVA",
              "hasPlan": true,
              "planId": "{{PlanA}}",
              "planCode": "PRO",
              "planName": "Plan Pro",
              "planMaxActiveAccounts": 20,
              "hasApplicableQuota": true,
              "effectiveMaxActiveAccounts": 10,
              "validFrom": "2026-01-01",
              "validUntil": "2027-01-01",
              "commercialValidityStatus": "VALID",
              "mayAuthenticate": true
            }]
          },
          "evaluatedAt": "2026-12-02T19:50:00.1234567-06:00"
        }
        """;

        var client = CreatePlatformClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, validJson)));
        var ok = await client.GetContractedCapacityAsync("jwt", TestContext.Current.CancellationToken);
        Assert.True(ok.IsSuccess);
        Assert.Single(ok.Data!.Data!.Tenants);

        var mismatchedJson = validJson.Replace("\"totalTenants\": 1,", "\"totalTenants\": 2,", StringComparison.Ordinal);
        var badClient = CreatePlatformClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, mismatchedJson)));
        var bad = await badClient.GetContractedCapacityAsync("jwt", TestContext.Current.CancellationToken);
        Assert.Equal(ProviderFetchOutcome.Unavailable, bad.Outcome);
        Assert.Equal(BiErrorCodes.PlatformIncompatiblePayload, bad.ErrorCode);
    }

    [Fact]
    public async Task Identity_Metrics_Client_Distinguishes_Available_Unavailable_And_SecurityRejected()
    {
        var unavailableJson = """
        {
          "kpiKey": "ENABLED_ACCOUNTS_BY_TENANT",
          "status": "UNAVAILABLE",
          "data": null,
          "coverage": {
            "source": "CONFIGURED_TENANT_DATABASES",
            "isAuthoritativeGlobal": false,
            "configuredTenantCount": 0,
            "coveredTenantCount": 0,
            "coveredTenantIds": [],
            "unavailableTenantIds": []
          },
          "evaluatedAtGmt6": "2026-12-02T19:50:00-06:00",
          "reason": "NO_CONFIGURED_TENANT_DATABASES"
        }
        """;

        var unavailableClient = CreateIdentityMetricsClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, unavailableJson)));
        var res = await unavailableClient.GetEnabledAccountsByTenantAsync("jwt", TestContext.Current.CancellationToken);
        Assert.True(res.IsSuccess);
        Assert.Equal(KpiStatus.Unavailable, res.Data!.Status);
        Assert.Null(res.Data.Data);

        var forbiddenClient = CreateIdentityMetricsClient((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)));
        var rej = await forbiddenClient.GetEnabledAccountsByTenantAsync("jwt", TestContext.Current.CancellationToken);
        Assert.Equal(ProviderFetchOutcome.SecurityRejected, rej.Outcome);
    }

    [Fact]
    public async Task Agenda_Client_Validates_Six_Statuses_And_Period_Echo()
    {
        var period = new DashboardPeriod(
            new DateOnly(2026, 11, 1),
            new DateOnly(2026, 11, 30),
            new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.FromHours(-6)),
            new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(-6)));

        var validJson = $$"""
        {
          "kpiKey": "APPOINTMENT_ACTIVITY",
          "status": "AVAILABLE",
          "data": {
            "total": 3,
            "byStatus": { "PROGRAMADA": 1, "CONFIRMADA": 1, "EN_CURSO": 0, "COMPLETADA": 1, "CANCELADA": 0, "NO_ASISTIO": 0 },
            "byTenant": [
              { "tenantId": "{{T1}}", "total": 2, "byStatus": { "PROGRAMADA": 1, "CONFIRMADA": 1, "EN_CURSO": 0, "COMPLETADA": 0, "CANCELADA": 0, "NO_ASISTIO": 0 } },
              { "tenantId": "{{T2}}", "total": 1, "byStatus": { "PROGRAMADA": 0, "CONFIRMADA": 0, "EN_CURSO": 0, "COMPLETADA": 1, "CANCELADA": 0, "NO_ASISTIO": 0 } }
            ]
          },
          "coverage": {
            "source": "CONFIGURED_TENANT_DATABASES",
            "isAuthoritativeGlobal": false,
            "configuredTenantCount": 2,
            "coveredTenantCount": 2,
            "coveredTenantIds": ["{{T1}}", "{{T2}}"],
            "unavailableTenantIds": []
          },
          "evaluatedAtGmt6": "2026-12-02T20:00:00-06:00",
          "periodStartGmt6": "2026-11-01",
          "periodEndGmt6": "2026-11-30",
          "reason": null
        }
        """;

        var okClient = CreateAgendaClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, validJson)));
        var ok = await okClient.GetPlatformActivityAsync("jwt", period, TestContext.Current.CancellationToken);
        Assert.True(ok.IsSuccess);
        Assert.Equal(3, ok.Data!.Data!.Total);

        var unknownStatusJson = validJson.Replace("\"NO_ASISTIO\": 0", "\"EXTRA\": 0", StringComparison.Ordinal);
        var badClient = CreateAgendaClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, unknownStatusJson)));
        var bad = await badClient.GetPlatformActivityAsync("jwt", period, TestContext.Current.CancellationToken);
        Assert.Equal(ProviderFetchOutcome.Unavailable, bad.Outcome);
        Assert.Equal(BiErrorCodes.AgendaIncompatiblePayload, bad.ErrorCode);

        var wrongPeriodJson = validJson.Replace("\"periodEndGmt6\": \"2026-11-30\"", "\"periodEndGmt6\": \"2026-11-29\"", StringComparison.Ordinal);
        var badPeriodClient = CreateAgendaClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, wrongPeriodJson)));
        var badPeriod = await badPeriodClient.GetPlatformActivityAsync("jwt", period, TestContext.Current.CancellationToken);
        Assert.Equal(ProviderFetchOutcome.Unavailable, badPeriod.Outcome);
    }

    [Fact]
    public async Task Documents_Client_Supports_Int64_Counts_Above_Int32_MaxValue_And_Preserves_TotalSizeKb()
    {
        const long largeDocs = 3_000_000_000L;
        const long largeKb = 9_000_000_000L;

        var validJson = $$"""
        {
          "kpiKey": "DOCUMENT_CONSUMPTION",
          "status": "AVAILABLE",
          "data": {
            "totalDocuments": {{largeDocs}},
            "totalSizeKb": {{largeKb}},
            "byTenant": [
              { "tenantId": "{{T1}}", "totalDocuments": {{largeDocs}}, "totalSizeKb": {{largeKb}} }
            ]
          },
          "coverage": {
            "source": "CONFIGURED_TENANT_DATABASES",
            "isAuthoritativeGlobal": false,
            "configuredTenantCount": 1,
            "coveredTenantCount": 1,
            "coveredTenantIds": ["{{T1}}"],
            "unavailableTenantIds": []
          },
          "evaluatedAtGmt6": "2026-12-02T20:02:00-06:00",
          "periodStartGmt6": null,
          "periodEndGmt6": null,
          "reason": null
        }
        """;

        var client = CreateDocumentsClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, validJson)));
        var res = await client.GetPlatformConsumptionAsync("jwt", null, TestContext.Current.CancellationToken);

        Assert.True(res.IsSuccess);
        Assert.Equal(largeDocs, res.Data!.Data!.TotalDocuments);
        Assert.Equal(largeKb, res.Data.Data.TotalSizeKb);
    }

    private static PlatformTenantsClient CreatePlatformClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) =>
        new(
            new HttpClient(new StubHandler(responder)) { BaseAddress = new Uri("https://platform.internal"), Timeout = Timeout.InfiniteTimeSpan },
            CreateOptions(),
            new InMemoryTestLogger<PlatformTenantsClient>());

    private static IdentityMetricsClient CreateIdentityMetricsClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) =>
        new(
            new HttpClient(new StubHandler(responder)) { BaseAddress = new Uri("https://identity.internal"), Timeout = Timeout.InfiniteTimeSpan },
            CreateOptions(),
            new InMemoryTestLogger<IdentityMetricsClient>());

    private static AgendaMetricsClient CreateAgendaClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) =>
        new(
            new HttpClient(new StubHandler(responder)) { BaseAddress = new Uri("https://agenda.internal"), Timeout = Timeout.InfiniteTimeSpan },
            CreateOptions(),
            new InMemoryTestLogger<AgendaMetricsClient>());

    private static DocumentsMetricsClient CreateDocumentsClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) =>
        new(
            new HttpClient(new StubHandler(responder)) { BaseAddress = new Uri("https://documents.internal"), Timeout = Timeout.InfiniteTimeSpan },
            CreateOptions(),
            new InMemoryTestLogger<DocumentsMetricsClient>());

    private static IOptions<ProvidersOptions> CreateOptions() =>
        Options.Create(new ProvidersOptions
        {
            Identity = new ProviderEndpointOptions { BaseUrl = "https://identity.internal" },
            Platform = new ProviderEndpointOptions { BaseUrl = "https://platform.internal" },
            Agenda = new ProviderEndpointOptions { BaseUrl = "https://agenda.internal" },
            Documents = new ProviderEndpointOptions { BaseUrl = "https://documents.internal" }
        });

    private static HttpResponseMessage JsonResponse(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
