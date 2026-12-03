using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Configuration;
using Saas.Bi.Api.Integrations.Platform;
using Xunit;

namespace Saas.Bi.IntegrationTests;

public sealed class PlatformTenantsClientTests
{
    [Fact]
    public async Task Valid_TenantsByState_With_Real_Zero_Returns_Success()
    {
        var logger = new InMemoryTestLogger<PlatformTenantsClient>();
        var jwt = "eyJ.platform-bearer.sig";
        var payload = JsonSerializer.Serialize(new
        {
            kpiKey = PlatformTenantsClient.ExpectedKpiKey,
            status = KpiStatus.Available,
            data = new
            {
                totalTenants = 0L,
                byOperationalState = new[]
                {
                    new { operationalState = "ACTIVA", count = 0L },
                    new { operationalState = "SUSPENDIDA", count = 0L }
                }
            },
            evaluatedAt = "2026-12-02T12:00:00-06:00"
        });

        var client = CreateClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, payload)), logger);
        var result = await client.GetTenantsByOperationalStateAsync(jwt, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data?.Data);
        Assert.Equal(0L, result.Data.Data.TotalTenants);
        Assert.DoesNotContain(logger.Messages, m => m.Contains(jwt, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Security_Rejection_Maps_To_SecurityRejected(HttpStatusCode statusCode)
    {
        var client = CreateClient((_, _) => Task.FromResult(new HttpResponseMessage(statusCode)));
        var result = await client.GetTenantsByOperationalStateAsync("jwt", TestContext.Current.CancellationToken);

        Assert.Equal(ProviderFetchOutcome.SecurityRejected, result.Outcome);
    }

    [Fact]
    public async Task Unavailable_Timeout_And_Invalid_Contract_Map_To_Unavailable()
    {
        var serviceUnavailable = CreateClient((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        var timeout = CreateClient((_, _) => throw new TaskCanceledException("timeout"));
        var wrongKpiKey = CreateClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK,
            JsonSerializer.Serialize(new
            {
                kpiKey = "wrong.key",
                status = KpiStatus.Available,
                data = new { totalTenants = 1L, byOperationalState = Array.Empty<object>() },
                evaluatedAt = "2026-12-02T12:00:00-06:00"
            }))));

        Assert.Equal(ProviderFetchOutcome.Unavailable,
            (await serviceUnavailable.GetTenantsByOperationalStateAsync("jwt", TestContext.Current.CancellationToken)).Outcome);
        Assert.Equal(ProviderFetchOutcome.Unavailable,
            (await timeout.GetTenantsByOperationalStateAsync("jwt", TestContext.Current.CancellationToken)).Outcome);
        Assert.Equal(ProviderFetchOutcome.Unavailable,
            (await wrongKpiKey.GetTenantsByOperationalStateAsync("jwt", TestContext.Current.CancellationToken)).Outcome);
    }

    [Fact]
    public async Task Valid_Zero_TotalTenants_With_Empty_Breakdown_Returns_Success()
    {
        var payload = """
        {
          "kpiKey": "platform.tenants_by_operational_state",
          "status": "AVAILABLE",
          "data": {
            "totalTenants": 0,
            "byOperationalState": []
          },
          "evaluatedAt": "2026-12-02T12:00:00-06:00"
        }
        """;
        var client = CreateClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, payload)));

        var result = await client.GetTenantsByOperationalStateAsync("jwt", TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess);
        Assert.Equal(0L, result.Data!.Data!.TotalTenants);
    }

    [Theory]
    [MemberData(nameof(InvalidPlatformPayloads))]
    public async Task Contractual_Violations_Return_Unavailable_IncompatiblePayload(string invalidJson)
    {
        var client = CreateClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, invalidJson)));

        var result = await client.GetTenantsByOperationalStateAsync("jwt", TestContext.Current.CancellationToken);

        Assert.Equal(ProviderFetchOutcome.Unavailable, result.Outcome);
        Assert.Equal(BiErrorCodes.PlatformIncompatiblePayload, result.ErrorCode);
    }

    public static TheoryData<string> InvalidPlatformPayloads() =>
    [
        // totalTenants ausente
        """{"kpiKey":"platform.tenants_by_operational_state","status":"AVAILABLE","data":{"byOperationalState":[{"operationalState":"ACTIVA","count":1}]},"evaluatedAt":"2026-12-02T12:00:00-06:00"}""",
        // count ausente
        """{"kpiKey":"platform.tenants_by_operational_state","status":"AVAILABLE","data":{"totalTenants":1,"byOperationalState":[{"operationalState":"ACTIVA"}]},"evaluatedAt":"2026-12-02T12:00:00-06:00"}""",
        // estado operativo desconocido
        """{"kpiKey":"platform.tenants_by_operational_state","status":"AVAILABLE","data":{"totalTenants":1,"byOperationalState":[{"operationalState":"CERRADA","count":1}]},"evaluatedAt":"2026-12-02T12:00:00-06:00"}""",
        // estado duplicado
        """{"kpiKey":"platform.tenants_by_operational_state","status":"AVAILABLE","data":{"totalTenants":2,"byOperationalState":[{"operationalState":"ACTIVA","count":1},{"operationalState":"ACTIVA","count":1}]},"evaluatedAt":"2026-12-02T12:00:00-06:00"}""",
        // cantidad negativa
        """{"kpiKey":"platform.tenants_by_operational_state","status":"AVAILABLE","data":{"totalTenants":0,"byOperationalState":[{"operationalState":"ACTIVA","count":-1}]},"evaluatedAt":"2026-12-02T12:00:00-06:00"}""",
        // totalTenants incoherente con desglose
        """{"kpiKey":"platform.tenants_by_operational_state","status":"AVAILABLE","data":{"totalTenants":5,"byOperationalState":[{"operationalState":"ACTIVA","count":2},{"operationalState":"SUSPENDIDA","count":1}]},"evaluatedAt":"2026-12-02T12:00:00-06:00"}""",
        // desbordamiento aritmético
        """{"kpiKey":"platform.tenants_by_operational_state","status":"AVAILABLE","data":{"totalTenants":9223372036854775807,"byOperationalState":[{"operationalState":"ACTIVA","count":9223372036854775807},{"operationalState":"SUSPENDIDA","count":1}]},"evaluatedAt":"2026-12-02T12:00:00-06:00"}""",
        // propiedades JSON ambiguas por capitalización
        """{"kpiKey":"platform.tenants_by_operational_state","status":"AVAILABLE","data":{"totalTenants":1,"TotalTenants":99,"byOperationalState":[{"operationalState":"ACTIVA","count":1}]},"evaluatedAt":"2026-12-02T12:00:00-06:00"}""",
        // AVAILABLE con data null
        """{"kpiKey":"platform.tenants_by_operational_state","status":"AVAILABLE","data":null,"evaluatedAt":"2026-12-02T12:00:00-06:00"}""",
        // UNAVAILABLE con data no nula
        """{"kpiKey":"platform.tenants_by_operational_state","status":"UNAVAILABLE","data":{"totalTenants":0,"byOperationalState":[]},"evaluatedAt":"2026-12-02T12:00:00-06:00"}""",
        // evaluatedAt sin offset GMT-6
        """{"kpiKey":"platform.tenants_by_operational_state","status":"AVAILABLE","data":{"totalTenants":0,"byOperationalState":[]},"evaluatedAt":"2026-12-02T18:00:00Z"}"""
    ];

    private static PlatformTenantsClient CreateClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder,
        InMemoryTestLogger<PlatformTenantsClient>? logger = null)
    {
        var httpClient = new HttpClient(new StubMessageHandler(responder))
        {
            BaseAddress = new Uri("https://platform.internal")
        };
        var opts = Options.Create(new ProvidersOptions
        {
            Platform = new ProviderEndpointOptions { BaseUrl = "https://platform.internal", MaxResponseBytes = 1_048_576 }
        });
        return new PlatformTenantsClient(httpClient, opts, logger ?? new InMemoryTestLogger<PlatformTenantsClient>());
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed class StubMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
