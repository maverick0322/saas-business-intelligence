using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.IdentityModel.Tokens;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Features.ClinicDashboard;
using Saas.Bi.Api.Security;
using Xunit;

namespace Saas.Bi.IntegrationTests;

public sealed class ClinicDashboardIntegrationTests
{
    private static readonly Guid AdminClinicId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Guid TenantA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Spec1 = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact]
    public async Task Disabled_Mode_Does_Not_Expose_Clinic_Dashboard()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/v1/bi/clinic/dashboard", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AdminClinica_Gets_Four_Ordered_Kpis_With_Single_AuthMe_And_Ignores_Client_Tenant_Overrides()
    {
        using var rsa = RSA.Create(2048);
        var authMeCalls = 0;

        await using var factory = CreateEnabledFactory(rsa, (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/v1/auth/me")
            {
                Interlocked.Increment(ref authMeCalls);
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, JsonSerializer.Serialize(new
                {
                    id = AdminClinicId,
                    tenantId = TenantA,
                    role = BiRoles.AdminClinica,
                    active = true, mustChangePassword = false
                })));
            }

            return Task.FromResult(path switch
            {
                "/v1/metrics/clinic/activity" => JsonResponse(HttpStatusCode.OK, AgendaClinicJson("2026-11-01", "2026-11-30")),
                "/v1/metrics/clinic/operating-rooms" => JsonResponse(HttpStatusCode.OK, AgendaOperatingRoomsJson("2026-11-01", "2026-11-30")),
                "/v1/metrics/clinic/encounters" => JsonResponse(HttpStatusCode.OK, ClinicalEncountersJson("2026-11-01", "2026-11-30")),
                "/v1/metrics/clinic/payments" => JsonResponse(HttpStatusCode.OK, BillingPaymentsJson("2026-11-01", "2026-11-30")),
                "/v1/metrics/clinic/cuts" => JsonResponse(HttpStatusCode.OK, BillingCutsJson("2026-11-01", "2026-11-30")),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            });
        });

        using var client = factory.CreateClient();
        var jwt = SignRs256(rsa, AdminClinicId, BiRoles.AdminClinica, TenantA);
        using var req = new HttpRequestMessage(
            HttpMethod.Get,
            $"/v1/bi/clinic/dashboard?fromDateGmt6=2026-11-01&toDateGmt6=2026-11-30&tenantId={Guid.NewGuid()}");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        req.Headers.Add("X-Tenant-Id", Guid.NewGuid().ToString());

        using var resp = await client.SendAsync(req, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var indicators = doc.RootElement.GetProperty("indicators").EnumerateArray().ToArray();
        Assert.Equal(5, indicators.Length);
        Assert.Equal(ClinicDashboardKpiKeys.ClinicActivity, indicators[0].GetProperty("kpiKey").GetString());
        Assert.Equal(ClinicDashboardKpiKeys.CompletedEncounters, indicators[1].GetProperty("kpiKey").GetString());
        Assert.Equal(ClinicDashboardKpiKeys.ClinicPayments, indicators[2].GetProperty("kpiKey").GetString());
        Assert.Equal(ClinicDashboardKpiKeys.ClinicCuts, indicators[3].GetProperty("kpiKey").GetString());
        Assert.Equal(ClinicDashboardKpiKeys.OperatingRoomsUsage, indicators[4].GetProperty("kpiKey").GetString());
        Assert.All(indicators, i => Assert.Equal(KpiStatus.Available, i.GetProperty("status").GetString()));
        Assert.Equal(1, authMeCalls);
    }

    [Theory]
    [InlineData(BiRoles.SuperAdmin, false)]
    [InlineData(BiRoles.Especialista, true)]
    [InlineData(BiRoles.Auxiliar, true)]
    public async Task Non_AdminClinica_Roles_Are_Rejected_With_Forbidden_Before_Providers(string role, bool withTenant)
    {
        using var rsa = RSA.Create(2048);
        var providerCalls = 0;
        await using var factory = CreateEnabledFactory(rsa, (_, _) =>
        {
            Interlocked.Increment(ref providerCalls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var client = factory.CreateClient();
        var jwt = SignRs256(rsa, Guid.NewGuid(), role, withTenant ? TenantA : null);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/bi/clinic/dashboard");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        using var resp = await client.SendAsync(req, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        Assert.Equal(0, providerCalls);
    }

    [Fact]
    public async Task Billing_NotApplicable_Returns_Null_Financial_Data_While_Preserving_Agenda_And_Clinical()
    {
        using var rsa = RSA.Create(2048);
        await using var factory = CreateEnabledFactory(rsa, (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            return Task.FromResult(path switch
            {
                "/v1/auth/me" => JsonResponse(HttpStatusCode.OK, JsonSerializer.Serialize(new
                {
                    id = AdminClinicId,
                    tenantId = TenantA,
                    role = BiRoles.AdminClinica,
                    active = true, mustChangePassword = false
                })),
                "/v1/metrics/clinic/activity" => JsonResponse(HttpStatusCode.OK, AgendaClinicJson(null, null)),
                "/v1/metrics/clinic/operating-rooms" => JsonResponse(HttpStatusCode.OK, AgendaOperatingRoomsJson(null, null)),
                "/v1/metrics/clinic/encounters" => JsonResponse(HttpStatusCode.OK, ClinicalEncountersJson(null, null)),
                "/v1/metrics/clinic/payments" => JsonResponse(HttpStatusCode.OK, BillingNotApplicableJson("RECORDED_PAYMENTS")),
                "/v1/metrics/clinic/cuts" => JsonResponse(HttpStatusCode.OK, BillingNotApplicableJson("CUTS_STATUS")),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            });
        });

        using var client = factory.CreateClient();
        var jwt = SignRs256(rsa, AdminClinicId, BiRoles.AdminClinica, TenantA);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/bi/clinic/dashboard");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        using var resp = await client.SendAsync(req, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var indicators = doc.RootElement.GetProperty("indicators").EnumerateArray().ToArray();
        Assert.Equal(KpiStatus.Available, indicators[0].GetProperty("status").GetString());
        Assert.Equal(KpiStatus.Available, indicators[1].GetProperty("status").GetString());
        Assert.Equal(KpiStatus.NotApplicable, indicators[2].GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, indicators[2].GetProperty("data").ValueKind);
        Assert.Equal(KpiStatus.NotApplicable, indicators[3].GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, indicators[3].GetProperty("data").ValueKind);
    }

    [Fact]
    public async Task Provider_Security_Rejection_Blocks_Whole_Clinic_Dashboard()
    {
        using var rsa = RSA.Create(2048);
        await using var factory = CreateEnabledFactory(rsa, (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            return Task.FromResult(path switch
            {
                "/v1/auth/me" => JsonResponse(HttpStatusCode.OK, JsonSerializer.Serialize(new
                {
                    id = AdminClinicId,
                    tenantId = TenantA,
                    role = BiRoles.AdminClinica,
                    active = true, mustChangePassword = false
                })),
                "/v1/metrics/clinic/activity" => JsonResponse(HttpStatusCode.OK, AgendaClinicJson(null, null)),
                "/v1/metrics/clinic/operating-rooms" => JsonResponse(HttpStatusCode.OK, AgendaOperatingRoomsJson(null, null)),
                "/v1/metrics/clinic/encounters" => new HttpResponseMessage(HttpStatusCode.Forbidden),
                "/v1/metrics/clinic/payments" => JsonResponse(HttpStatusCode.OK, BillingPaymentsJson(null, null)),
                "/v1/metrics/clinic/cuts" => JsonResponse(HttpStatusCode.OK, BillingCutsJson(null, null)),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            });
        });

        using var client = factory.CreateClient();
        var jwt = SignRs256(rsa, AdminClinicId, BiRoles.AdminClinica, TenantA);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/bi/clinic/dashboard");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        using var resp = await client.SendAsync(req, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Overlapping_Concurrent_Clinic_Requests_Isolate_Tokens_And_Tenants()
    {
        using var rsa = RSA.Create(2048);
        var admin1 = Guid.NewGuid();
        var tenant1 = Guid.NewGuid();
        var admin2 = Guid.NewGuid();
        var tenant2 = Guid.NewGuid();
        var jwt1 = SignRs256(rsa, admin1, BiRoles.AdminClinica, tenant1);
        var jwt2 = SignRs256(rsa, admin2, BiRoles.AdminClinica, tenant2);

        var barrier1 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var barrier2 = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observed = new ConcurrentBag<(Guid Tenant, string Token)>();

        await using var factory = CreateEnabledFactory(rsa, async (req, ct) =>
        {
            var token = req.Headers.Authorization?.Parameter ?? string.Empty;
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/v1/auth/me")
            {
                var (aid, tid) = token == jwt1 ? (admin1, tenant1) : (admin2, tenant2);
                observed.Add((tid, token));
                if (token == jwt1)
                {
                    barrier1.TrySetResult();
                    await barrier2.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                }
                else
                {
                    barrier2.TrySetResult();
                    await barrier1.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                }

                return JsonResponse(HttpStatusCode.OK, JsonSerializer.Serialize(new
                {
                    id = aid,
                    tenantId = tid,
                    role = BiRoles.AdminClinica,
                    active = true, mustChangePassword = false
                }));
            }

            return path switch
            {
                "/v1/metrics/clinic/activity" => JsonResponse(HttpStatusCode.OK, AgendaClinicJson(null, null)),
                "/v1/metrics/clinic/operating-rooms" => JsonResponse(HttpStatusCode.OK, AgendaOperatingRoomsJson(null, null)),
                "/v1/metrics/clinic/encounters" => JsonResponse(HttpStatusCode.OK, ClinicalEncountersJson(null, null)),
                "/v1/metrics/clinic/payments" => JsonResponse(HttpStatusCode.OK, BillingPaymentsJson(null, null)),
                "/v1/metrics/clinic/cuts" => JsonResponse(HttpStatusCode.OK, BillingCutsJson(null, null)),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        });

        using var client = factory.CreateClient();
        var req1 = new HttpRequestMessage(HttpMethod.Get, "/v1/bi/clinic/dashboard");
        req1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt1);
        var req2 = new HttpRequestMessage(HttpMethod.Get, "/v1/bi/clinic/dashboard");
        req2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt2);

        var responses = await Task.WhenAll(
            client.SendAsync(req1, TestContext.Current.CancellationToken),
            client.SendAsync(req2, TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        Assert.Equal(HttpStatusCode.OK, responses[1].StatusCode);
        Assert.Contains((tenant1, jwt1), observed);
        Assert.Contains((tenant2, jwt2), observed);
    }

    private static WebApplicationFactory<Program> CreateEnabledFactory(
        RSA rsa,
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
    {
        var pem = rsa.ExportSubjectPublicKeyInfoPem();
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("BiApi:Enabled", "true");
            builder.UseSetting("Jwt:PublicKeyPem", pem);
            builder.UseSetting("Providers:Identity:BaseUrl", "https://identity.internal");
            builder.UseSetting("Providers:Platform:BaseUrl", "https://platform.internal");
            builder.UseSetting("Providers:Agenda:BaseUrl", "https://agenda.internal");
            builder.UseSetting("Providers:Documents:BaseUrl", "https://documents.internal");
            builder.UseSetting("Providers:Clinical:BaseUrl", "https://clinical.internal");
            builder.UseSetting("Providers:Billing:BaseUrl", "https://billing.internal");
            builder.ConfigureServices(services =>
            {
                services.ConfigureAll<HttpClientFactoryOptions>(options =>
                {
                    options.HttpMessageHandlerBuilderActions.Add(handlerBuilder =>
                    {
                        handlerBuilder.PrimaryHandler = new StubHandler(responder);
                    });
                });
            });
        });
    }

    private static string SignRs256(RSA rsa, Guid sub, string role, Guid? tenantId)
    {
        var iat = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var dict = new Dictionary<string, object>
        {
            ["sub"] = sub.ToString(),
            ["email"] = "admin@clinic.local",
            ["jti"] = Guid.NewGuid().ToString(),
            ["iss"] = "saas-identity",
            ["aud"] = "vital-saas",
            ["role"] = role,
            ["full_name"] = "Clinic Admin",
            ["iat"] = iat,
            ["nbf"] = iat,
            ["exp"] = iat + 900
        };
        if (tenantId is Guid t)
        {
            dict["tenant_id"] = t.ToString();
        }

        var header = Base64UrlEncoder.Encode("{\"alg\":\"RS256\",\"typ\":\"JWT\"}"u8.ToArray());
        var payload = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(dict)));
        var input = $"{header}.{payload}";
        var sig = rsa.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{input}.{Base64UrlEncoder.Encode(sig)}";
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string AgendaClinicJson(string? pStart, string? pEnd)
    {
        var ps = pStart is null ? "null" : $"\"{pStart}\"";
        var pe = pEnd is null ? "null" : $"\"{pEnd}\"";
        return $$$"""{"kpiKey":"AGENDA_ACTIVITY","status":"AVAILABLE","data":{"total":2,"byStatus":{"PROGRAMADA":1,"CONFIRMADA":0,"EN_CURSO":0,"COMPLETADA":1,"CANCELADA":0,"NO_ASISTIO":0}},"evaluatedAtGmt6":"2026-12-02T20:00:00-06:00","periodStartGmt6":{{{ps}}},"periodEndGmt6":{{{pe}}}}""";
    }

    private static string AgendaOperatingRoomsJson(string? pStart, string? pEnd)
    {
        var ps = pStart is null ? "null" : $"\"{pStart}\"";
        var pe = pEnd is null ? "null" : $"\"{pEnd}\"";
        var roomId = Guid.Parse("44444444-4444-4444-4444-444444444444");
        return $$$"""{"kpiKey":"OPERATING_ROOM_USAGE","status":"AVAILABLE","data":{"totalOperatingRooms":1,"activeOperatingRooms":1,"totalReservations":2,"byStatus":{"PENDIENTE_CONFIRMACION":0,"CONFIRMADA":1,"RECHAZADA":0,"CANCELADA":0,"COMPLETADA":1},"confirmedHours":3.5,"pendingHours":0.0,"byRoom":[{"operatingRoomId":"{{{roomId}}}","roomCode":"QUIR-01","roomName":"Quirófano Central 1","active":true,"totalReservations":2,"confirmedCount":1,"completedCount":1,"pendingCount":0,"rejectedCount":0,"cancelledCount":0,"confirmedHours":3.5,"utilizationRatePct":12.5}]},"evaluatedAtGmt6":"2026-12-02T20:00:00-06:00","periodStartGmt6":{{{ps}}},"periodEndGmt6":{{{pe}}}}""";
    }

    private static string ClinicalEncountersJson(string? pStart, string? pEnd)
    {
        var ps = pStart is null ? "null" : $"\"{pStart}\"";
        var pe = pEnd is null ? "null" : $"\"{pEnd}\"";
        return $$$"""{"kpiKey":"COMPLETED_ENCOUNTERS","status":"AVAILABLE","data":{"completedEncounters":3,"bySpecialist":[{"specialistId":"{{{Spec1}}}","completedEncounters":3}]},"evaluatedAtGmt6":"2026-12-02T20:00:00-06:00","periodStartGmt6":{{{ps}}},"periodEndGmt6":{{{pe}}},"reason":null}""";
    }

    private static string BillingPaymentsJson(string? pStart, string? pEnd)
    {
        var ps = pStart is null ? "null" : $"\"{pStart}\"";
        var pe = pEnd is null ? "null" : $"\"{pEnd}\"";
        return $$$"""{"kpiKey":"RECORDED_PAYMENTS","status":"AVAILABLE","data":{"totalMxn":500.00,"paymentCount":1,"byMethod":{"EFECTIVO":500.00,"TARJETA":0.00,"TRANSFERENCIA":0.00},"bySpecialist":[{"specialistId":"{{{Spec1}}}","paymentCount":1,"totalMxn":500.00,"byMethod":{"EFECTIVO":500.00,"TARJETA":0.00,"TRANSFERENCIA":0.00}}]},"evaluatedAtGmt6":"2026-12-02T20:00:00-06:00","periodStartGmt6":{{{ps}}},"periodEndGmt6":{{{pe}}},"reason":null}""";
    }

    private static string BillingCutsJson(string? pStart, string? pEnd)
    {
        var ps = pStart is null ? "null" : $"\"{pStart}\"";
        var pe = pEnd is null ? "null" : $"\"{pEnd}\"";
        return $$"""{"kpiKey":"CUTS_STATUS","status":"AVAILABLE","data":{"totalCuts":1,"preparadoCount":1,"observadoCount":0,"confirmadoCount":0,"confirmedAmountMxn":0.00,"observedAmountMxn":0.00,"preparadoAmountMxn":500.00},"evaluatedAtGmt6":"2026-12-02T20:00:00-06:00","periodStartGmt6":{{ps}},"periodEndGmt6":{{pe}},"reason":null}""";
    }

    private static string BillingNotApplicableJson(string kpiKey) =>
        $$"""{"kpiKey":"{{kpiKey}}","status":"NOT_APPLICABLE","data":null,"evaluatedAtGmt6":"2026-12-02T20:00:00-06:00","periodStartGmt6":null,"periodEndGmt6":null,"reason":"Esta clínica no tiene Billing habilitado."}""";

    private sealed class StubHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
