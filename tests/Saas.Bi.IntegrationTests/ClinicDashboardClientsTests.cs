using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Configuration;
using Saas.Bi.Api.Integrations.Agenda;
using Saas.Bi.Api.Integrations.Billing;
using Saas.Bi.Api.Integrations.Clinical;
using Saas.Bi.Api.Integrations.Platform;
using Xunit;

namespace Saas.Bi.IntegrationTests;

public sealed class ClinicDashboardClientsTests
{
    private static readonly Guid Spec1 = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public async Task Agenda_Clinic_Client_Validates_Contract_And_Rejects_Mismatched_Sum()
    {
        var validJson = """
        {
          "kpiKey": "AGENDA_ACTIVITY",
          "status": "AVAILABLE",
          "data": {
            "total": 4,
            "byStatus": { "PROGRAMADA": 1, "CONFIRMADA": 1, "EN_CURSO": 0, "COMPLETADA": 2, "CANCELADA": 0, "NO_ASISTIO": 0 }
          },
          "evaluatedAtGmt6": "2026-12-02T19:50:00-06:00",
          "periodStartGmt6": null,
          "periodEndGmt6": null
        }
        """;

        var okClient = CreateAgendaClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, validJson)));
        var ok = await okClient.GetClinicActivityAsync("jwt", null, TestContext.Current.CancellationToken);
        Assert.True(ok.IsSuccess);
        Assert.Equal(4L, ok.Data!.Data!.Total);

        var badSum = validJson.Replace("\"total\": 4", "\"total\": 9", StringComparison.Ordinal);
        var badClient = CreateAgendaClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, badSum)));
        var bad = await badClient.GetClinicActivityAsync("jwt", null, TestContext.Current.CancellationToken);
        Assert.Equal(ProviderFetchOutcome.Unavailable, bad.Outcome);
        Assert.Equal(BiErrorCodes.AgendaIncompatiblePayload, bad.ErrorCode);
    }

    [Fact]
    public async Task Agenda_OperatingRooms_Client_Validates_Contract_And_Rejects_Mismatched_Totals()
    {
        var roomId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var validJson = $$"""
        {
          "kpiKey": "OPERATING_ROOM_USAGE",
          "status": "AVAILABLE",
          "data": {
            "totalOperatingRooms": 1,
            "activeOperatingRooms": 1,
            "totalReservations": 3,
            "byStatus": {
              "PENDIENTE_CONFIRMACION": 1,
              "CONFIRMADA": 1,
              "RECHAZADA": 0,
              "CANCELADA": 0,
              "COMPLETADA": 1
            },
            "confirmedHours": 3.5,
            "pendingHours": 1.5,
            "byRoom": [
              {
                "operatingRoomId": "{{roomId}}",
                "roomCode": "QUIR-01",
                "roomName": "Quirófano Central 1",
                "active": true,
                "totalReservations": 3,
                "confirmedCount": 1,
                "completedCount": 1,
                "pendingCount": 1,
                "rejectedCount": 0,
                "cancelledCount": 0,
                "confirmedHours": 3.5,
                "utilizationRatePct": 12.5
              }
            ]
          },
          "evaluatedAtGmt6": "2026-12-10T10:00:00-06:00",
          "periodStartGmt6": null,
          "periodEndGmt6": null
        }
        """;

        var okClient = CreateAgendaClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, validJson)));
        var ok = await okClient.GetClinicOperatingRoomsUsageAsync("jwt", null, TestContext.Current.CancellationToken);
        Assert.True(ok.IsSuccess);
        Assert.Equal(3L, ok.Data!.Data!.TotalReservations);
        Assert.Equal(3.5m, ok.Data.Data.ConfirmedHours);
        Assert.Single(ok.Data.Data.ByRoom);

        var badSum = validJson.Replace("\"totalReservations\": 3,", "\"totalReservations\": 9,", StringComparison.Ordinal);
        var badClient = CreateAgendaClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, badSum)));
        var bad = await badClient.GetClinicOperatingRoomsUsageAsync("jwt", null, TestContext.Current.CancellationToken);
        Assert.Equal(ProviderFetchOutcome.Unavailable, bad.Outcome);
        Assert.Equal(BiErrorCodes.AgendaIncompatiblePayload, bad.ErrorCode);
    }

    [Fact]
    public async Task Clinical_Client_Validates_CompletedEncounters_And_Specialist_Sum()
    {
        var validJson = $$"""
        {
          "kpiKey": "COMPLETED_ENCOUNTERS",
          "status": "AVAILABLE",
          "data": {
            "completedEncounters": 5,
            "bySpecialist": [
              { "specialistId": "{{Spec1}}", "completedEncounters": 5 }
            ]
          },
          "evaluatedAtGmt6": "2026-12-02T19:50:00-06:00",
          "periodStartGmt6": null,
          "periodEndGmt6": null,
          "reason": null
        }
        """;

        var okClient = CreateClinicalClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, validJson)));
        var ok = await okClient.GetClinicEncountersAsync("jwt", null, TestContext.Current.CancellationToken);
        Assert.True(ok.IsSuccess);
        Assert.Equal(5L, ok.Data!.Data!.CompletedEncounters);

        var badSum = validJson.Replace("\"completedEncounters\": 5,", "\"completedEncounters\": 10,", StringComparison.Ordinal);
        var badClient = CreateClinicalClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, badSum)));
        var bad = await badClient.GetClinicEncountersAsync("jwt", null, TestContext.Current.CancellationToken);
        Assert.Equal(ProviderFetchOutcome.Unavailable, bad.Outcome);
        Assert.Equal(BiErrorCodes.ClinicalIncompatiblePayload, bad.ErrorCode);
    }

    [Theory]
    [InlineData("efectivo", "tarjeta", "transferencia")]
    [InlineData("EFECTIVO", "TARJETA", "TRANSFERENCIA")]
    public async Task Billing_Client_Supports_Decimal_Precision_And_NotApplicable_With_Null_Data(
        string efectivo, string tarjeta, string transferencia)
    {
        var paymentsJson = $$"""
        {
          "kpiKey": "RECORDED_PAYMENTS",
          "status": "AVAILABLE",
          "data": {
            "totalMxn": 1250.75,
            "paymentCount": 2,
            "byMethod": { "{{efectivo}}": 500.25, "{{tarjeta}}": 750.50, "{{transferencia}}": 0.00 },
            "bySpecialist": [
              {
                "specialistId": "{{Spec1}}",
                "paymentCount": 2,
                "totalMxn": 1250.75,
                "byMethod": { "{{efectivo}}": 500.25, "{{tarjeta}}": 750.50, "{{transferencia}}": 0.00 }
              }
            ]
          },
          "evaluatedAtGmt6": "2026-12-02T19:50:00-06:00",
          "periodStartGmt6": null,
          "periodEndGmt6": null,
          "reason": null
        }
        """;

        var cutsNotApplicableJson = """
        {
          "kpiKey": "CUTS_STATUS",
          "status": "NOT_APPLICABLE",
          "data": null,
          "evaluatedAtGmt6": "2026-12-02T19:50:00-06:00",
          "periodStartGmt6": null,
          "periodEndGmt6": null,
          "reason": "Esta clínica no tiene Billing habilitado (CU-16 A2)."
        }
        """;

        var client = CreateBillingClient((req, _) => Task.FromResult(
            req.RequestUri!.AbsolutePath == BillingMetricsClient.ClinicPaymentsRelativePath
                ? JsonResponse(HttpStatusCode.OK, paymentsJson)
                : JsonResponse(HttpStatusCode.OK, cutsNotApplicableJson)));

        var payments = await client.GetClinicPaymentsAsync("jwt", null, TestContext.Current.CancellationToken);
        Assert.True(payments.IsSuccess);
        Assert.Equal(1250.75m, payments.Data!.Data!.TotalMxn);

        var cuts = await client.GetClinicCutsAsync("jwt", null, TestContext.Current.CancellationToken);
        Assert.True(cuts.IsSuccess);
        Assert.Equal(KpiStatus.NotApplicable, cuts.Data!.Status);
        Assert.Null(cuts.Data.Data);
    }

    private static AgendaMetricsClient CreateAgendaClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) =>
        new(
            new HttpClient(new StubHandler(responder)) { BaseAddress = new Uri("https://agenda.internal"), Timeout = Timeout.InfiniteTimeSpan },
            CreateOptions(),
            new InMemoryTestLogger<AgendaMetricsClient>());

    private static ClinicalMetricsClient CreateClinicalClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) =>
        new(
            new HttpClient(new StubHandler(responder)) { BaseAddress = new Uri("https://clinical.internal"), Timeout = Timeout.InfiniteTimeSpan },
            CreateOptions(),
            new InMemoryTestLogger<ClinicalMetricsClient>());

    private static BillingMetricsClient CreateBillingClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) =>
        new(
            new HttpClient(new StubHandler(responder)) { BaseAddress = new Uri("https://billing.internal"), Timeout = Timeout.InfiniteTimeSpan },
            CreateOptions(),
            new InMemoryTestLogger<BillingMetricsClient>());

    private static IOptions<ProvidersOptions> CreateOptions() =>
        Options.Create(new ProvidersOptions
        {
            Identity = new ProviderEndpointOptions { BaseUrl = "https://identity.internal" },
            Platform = new ProviderEndpointOptions { BaseUrl = "https://platform.internal" },
            Agenda = new ProviderEndpointOptions { BaseUrl = "https://agenda.internal" },
            Documents = new ProviderEndpointOptions { BaseUrl = "https://documents.internal" },
            Clinical = new ProviderEndpointOptions { BaseUrl = "https://clinical.internal" },
            Billing = new ProviderEndpointOptions { BaseUrl = "https://billing.internal" }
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
