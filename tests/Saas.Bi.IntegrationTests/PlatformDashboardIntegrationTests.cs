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
using Saas.Bi.Api.Features.PlatformDashboard;
using Saas.Bi.Api.Security;
using Xunit;

namespace Saas.Bi.IntegrationTests;

public sealed class PlatformDashboardIntegrationTests
{
    private static readonly Guid SuperAdminId = Guid.Parse("99999999-9999-9999-9999-999999999999");
    private static readonly Guid T1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid T2 = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid PlanA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

    [Fact]
    public async Task Disabled_Mode_Does_Not_Expose_Platform_Dashboard()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/v1/bi/platform/dashboard", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SuperAdmin_Gets_Four_Ordered_Kpis_With_Single_AuthMe_And_Single_ContractedCapacity_And_Bounded_Concurrency()
    {
        using var rsa = RSA.Create(2048);
        var callLog = new ConcurrentQueue<string>();
        var currentInFlightMetrics = 0;
        var maxInFlightMetrics = 0;
        var contractedCapacityCalls = 0;
        var authMeCalls = 0;

        await using var factory = CreateEnabledFactory(rsa, async (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            callLog.Enqueue(path);

            if (path == "/v1/auth/me")
            {
                Interlocked.Increment(ref authMeCalls);
                return JsonResponse(HttpStatusCode.OK, JsonSerializer.Serialize(new
                {
                    id = SuperAdminId,
                    tenantId = (Guid?)null,
                    role = BiRoles.SuperAdmin,
                    active = true, mustChangePassword = false
                }));
            }

            var active = Interlocked.Increment(ref currentInFlightMetrics);
            UpdateMax(ref maxInFlightMetrics, active);
            try
            {
                await Task.Yield();
                return path switch
                {
                    "/v1/bi/aggregates/tenants-by-state" => JsonResponse(HttpStatusCode.OK, TenantsByStateJson()),
                    "/v1/bi/aggregates/contracted-capacity" => HandleCapacity(ref contractedCapacityCalls),
                    "/v1/metrics/platform/enabled-accounts" => JsonResponse(HttpStatusCode.OK, EnabledAccountsJson()),
                    "/v1/metrics/platform/activity" => JsonResponse(HttpStatusCode.OK, AgendaActivityJson("2026-11-01", "2026-11-30")),
                    "/v1/metrics/platform/consumption" => JsonResponse(HttpStatusCode.OK, DocumentsConsumptionJson("2026-11-01", "2026-11-30")),
                    _ => new HttpResponseMessage(HttpStatusCode.NotFound)
                };
            }
            finally
            {
                Interlocked.Decrement(ref currentInFlightMetrics);
            }
        });

        using var client = factory.CreateClient();
        var jwt = SignRs256(rsa, SuperAdminId, BiRoles.SuperAdmin, null);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/bi/platform/dashboard?fromDateGmt6=2026-11-01&toDateGmt6=2026-11-30");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        using var resp = await client.SendAsync(req, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var body = await resp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        Assert.True(Gmt6Clock.TryParseStrictGmt6Timestamp(root.GetProperty("evaluatedAtGmt6").GetString(), out _));
        Assert.Equal("2026-11-01", root.GetProperty("period").GetProperty("fromDateGmt6").GetString());
        Assert.Equal("2026-11-30", root.GetProperty("period").GetProperty("toDateGmt6").GetString());

        var indicators = root.GetProperty("indicators").EnumerateArray().ToArray();
        Assert.Equal(4, indicators.Length);
        Assert.Equal(PlatformDashboardKpiKeys.TenantsByOperationalState, indicators[0].GetProperty("kpiKey").GetString());
        Assert.Equal(PlatformDashboardKpiKeys.PlanOccupancy, indicators[1].GetProperty("kpiKey").GetString());
        Assert.Equal(PlatformDashboardKpiKeys.AppointmentsActivity, indicators[2].GetProperty("kpiKey").GetString());
        Assert.Equal(PlatformDashboardKpiKeys.DocumentConsumption, indicators[3].GetProperty("kpiKey").GetString());
        Assert.All(indicators, i => Assert.Equal(KpiStatus.Available, i.GetProperty("status").GetString()));

        Assert.Equal(1, authMeCalls);
        Assert.Equal(1, contractedCapacityCalls);
        Assert.InRange(maxInFlightMetrics, 1, 4);
        Assert.Equal("/v1/auth/me", callLog.First());
    }

    [Theory]
    [InlineData("/v1/bi/platform/dashboard?fromDateGmt6=2026-11-01")]
    [InlineData("/v1/bi/platform/dashboard?fromDateGmt6=2026-11-10&toDateGmt6=2026-11-01")]
    [InlineData("/v1/bi/platform/dashboard?fromDateGmt6=2026-11-01&fromDateGmt6=2026-11-02&toDateGmt6=2026-11-05")]
    public async Task Invalid_Or_Duplicate_Period_Query_Returns_BadRequest_Without_Calling_Providers(string url)
    {
        using var rsa = RSA.Create(2048);
        var providerCalls = 0;
        await using var factory = CreateEnabledFactory(rsa, (_, _) =>
        {
            Interlocked.Increment(ref providerCalls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var client = factory.CreateClient();
        var jwt = SignRs256(rsa, SuperAdminId, BiRoles.SuperAdmin, null);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        using var resp = await client.SendAsync(req, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.Equal(0, providerCalls);
    }

    [Theory]
    [InlineData(BiRoles.AdminClinica)]
    [InlineData(BiRoles.Especialista)]
    [InlineData(BiRoles.Auxiliar)]
    public async Task Clinical_Roles_Are_Rejected_With_Forbidden_Before_Calling_Providers(string role)
    {
        using var rsa = RSA.Create(2048);
        var providerCalls = 0;
        await using var factory = CreateEnabledFactory(rsa, (_, _) =>
        {
            Interlocked.Increment(ref providerCalls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var client = factory.CreateClient();
        var jwt = SignRs256(rsa, Guid.NewGuid(), role, T1);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/bi/platform/dashboard");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        using var resp = await client.SendAsync(req, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        Assert.Equal(0, providerCalls);
    }

    [Fact]
    public async Task Provider_Security_Rejection_Blocks_Whole_Dashboard_Even_When_Zero_Eligible_Clinics()
    {
        using var rsa = RSA.Create(2048);
        await using var factory = CreateEnabledFactory(rsa, (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            return Task.FromResult(path switch
            {
                "/v1/auth/me" => JsonResponse(HttpStatusCode.OK, JsonSerializer.Serialize(new
                {
                    id = SuperAdminId,
                    tenantId = (Guid?)null,
                    role = BiRoles.SuperAdmin,
                    active = true, mustChangePassword = false
                })),
                "/v1/bi/aggregates/tenants-by-state" => JsonResponse(HttpStatusCode.OK, TenantsByStateJson()),
                "/v1/bi/aggregates/contracted-capacity" => JsonResponse(HttpStatusCode.OK, ZeroEligibleCapacityJson()),
                "/v1/metrics/platform/enabled-accounts" => new HttpResponseMessage(HttpStatusCode.Forbidden),
                "/v1/metrics/platform/activity" => JsonResponse(HttpStatusCode.OK, AgendaActivityJson(null, null)),
                "/v1/metrics/platform/consumption" => JsonResponse(HttpStatusCode.OK, DocumentsConsumptionJson(null, null)),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            });
        });

        using var client = factory.CreateClient();
        var jwt = SignRs256(rsa, SuperAdminId, BiRoles.SuperAdmin, null);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/bi/platform/dashboard");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        using var resp = await client.SendAsync(req, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Contracted_Capacity_Failure_Leaves_TenantsByState_Available_And_Marks_Dependent_Kpis_Unavailable()
    {
        using var rsa = RSA.Create(2048);
        await using var factory = CreateEnabledFactory(rsa, (req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            return Task.FromResult(path switch
            {
                "/v1/auth/me" => JsonResponse(HttpStatusCode.OK, JsonSerializer.Serialize(new
                {
                    id = SuperAdminId,
                    tenantId = (Guid?)null,
                    role = BiRoles.SuperAdmin,
                    active = true, mustChangePassword = false
                })),
                "/v1/bi/aggregates/tenants-by-state" => JsonResponse(HttpStatusCode.OK, TenantsByStateJson()),
                "/v1/bi/aggregates/contracted-capacity" => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
                "/v1/metrics/platform/enabled-accounts" => JsonResponse(HttpStatusCode.OK, EnabledAccountsJson()),
                "/v1/metrics/platform/activity" => JsonResponse(HttpStatusCode.OK, AgendaActivityJson(null, null)),
                "/v1/metrics/platform/consumption" => JsonResponse(HttpStatusCode.OK, DocumentsConsumptionJson(null, null)),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            });
        });

        using var client = factory.CreateClient();
        var jwt = SignRs256(rsa, SuperAdminId, BiRoles.SuperAdmin, null);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/bi/platform/dashboard");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);

        using var resp = await client.SendAsync(req, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var indicators = doc.RootElement.GetProperty("indicators").EnumerateArray().ToArray();
        Assert.Equal(KpiStatus.Available, indicators[0].GetProperty("status").GetString());
        Assert.Equal(KpiStatus.Unavailable, indicators[1].GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, indicators[1].GetProperty("data").ValueKind);
        Assert.Equal(KpiStatus.Unavailable, indicators[2].GetProperty("status").GetString());
        Assert.Equal(KpiStatus.Unavailable, indicators[3].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Overlapping_Concurrent_Http_Requests_With_Two_Tokens_Do_Not_Mix_Bearer_Headers()
    {
        using var rsa = RSA.Create(2048);
        var admin1 = Guid.NewGuid();
        var admin2 = Guid.NewGuid();
        var jwt1 = SignRs256(rsa, admin1, BiRoles.SuperAdmin, null);
        var jwt2 = SignRs256(rsa, admin2, BiRoles.SuperAdmin, null);

        var auth1Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var auth2Entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observedTokensPerAccount = new ConcurrentBag<(Guid Account, string Token)>();

        await using var factory = CreateEnabledFactory(rsa, async (req, ct) =>
        {
            var token = req.Headers.Authorization?.Parameter ?? string.Empty;
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/v1/auth/me")
            {
                var id = token == jwt1 ? admin1 : admin2;
                observedTokensPerAccount.Add((id, token));
                if (token == jwt1)
                {
                    auth1Entered.TrySetResult();
                    await auth2Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                }
                else
                {
                    auth2Entered.TrySetResult();
                    await auth1Entered.Task.WaitAsync(TimeSpan.FromSeconds(5), ct);
                }

                return JsonResponse(HttpStatusCode.OK, JsonSerializer.Serialize(new
                {
                    id,
                    tenantId = (Guid?)null,
                    role = BiRoles.SuperAdmin,
                    active = true, mustChangePassword = false
                }));
            }

            return path switch
            {
                "/v1/bi/aggregates/tenants-by-state" => JsonResponse(HttpStatusCode.OK, TenantsByStateJson()),
                "/v1/bi/aggregates/contracted-capacity" => JsonResponse(HttpStatusCode.OK, ContractedCapacityJson()),
                "/v1/metrics/platform/enabled-accounts" => JsonResponse(HttpStatusCode.OK, EnabledAccountsJson()),
                "/v1/metrics/platform/activity" => JsonResponse(HttpStatusCode.OK, AgendaActivityJson(null, null)),
                "/v1/metrics/platform/consumption" => JsonResponse(HttpStatusCode.OK, DocumentsConsumptionJson(null, null)),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound)
            };
        });

        using var client = factory.CreateClient();
        var req1 = new HttpRequestMessage(HttpMethod.Get, "/v1/bi/platform/dashboard");
        req1.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt1);
        var req2 = new HttpRequestMessage(HttpMethod.Get, "/v1/bi/platform/dashboard");
        req2.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt2);

        var responses = await Task.WhenAll(
            client.SendAsync(req1, TestContext.Current.CancellationToken),
            client.SendAsync(req2, TestContext.Current.CancellationToken));

        Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
        Assert.Equal(HttpStatusCode.OK, responses[1].StatusCode);
        Assert.Contains((admin1, jwt1), observedTokensPerAccount);
        Assert.Contains((admin2, jwt2), observedTokensPerAccount);
    }

    private static HttpResponseMessage HandleCapacity(ref int counter)
    {
        Interlocked.Increment(ref counter);
        return JsonResponse(HttpStatusCode.OK, ContractedCapacityJson());
    }

    private static void UpdateMax(ref int target, int value)
    {
        int current;
        while ((current = Volatile.Read(ref target)) < value)
        {
            if (Interlocked.CompareExchange(ref target, value, current) == current)
            {
                break;
            }
        }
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
            ["email"] = "admin@vital.local",
            ["jti"] = Guid.NewGuid().ToString(),
            ["iss"] = "saas-identity",
            ["aud"] = "vital-saas",
            ["role"] = role,
            ["full_name"] = "Test Actor",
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

    private static string TenantsByStateJson() => """
        {"kpiKey":"platform.tenants_by_operational_state","status":"AVAILABLE","data":{"totalTenants":2,"byOperationalState":[{"operationalState":"ACTIVA","count":1},{"operationalState":"SUSPENDIDA","count":1}]},"evaluatedAt":"2026-12-02T19:50:00-06:00"}
        """;

    private static string ContractedCapacityJson() => $$"""
        {"kpiKey":"platform.contracted_capacity","status":"AVAILABLE","data":{"totalTenants":2,"tenantsWithPlan":2,"tenantsWithoutPlan":0,"tenantsWithApplicableQuota":2,"tenantsWithoutApplicableQuota":0,"totalEffectiveMaxActiveAccounts":15,"byPlan":[{"planId":"{{PlanA}}","planCode":"PRO","planName":"Plan Pro","planMaxActiveAccounts":20,"tenantCount":2,"totalEffectiveMaxActiveAccounts":15}],"tenants":[{"tenantId":"{{T1}}","publicId":"c1","name":"Clínica 1","operationalState":"ACTIVA","hasPlan":true,"planId":"{{PlanA}}","planCode":"PRO","planName":"Plan Pro","planMaxActiveAccounts":20,"hasApplicableQuota":true,"effectiveMaxActiveAccounts":10,"validFrom":"2026-01-01","validUntil":"2027-01-01","commercialValidityStatus":"VALID","mayAuthenticate":true},{"tenantId":"{{T2}}","publicId":"c2","name":"Clínica 2","operationalState":"SUSPENDIDA","hasPlan":true,"planId":"{{PlanA}}","planCode":"PRO","planName":"Plan Pro","planMaxActiveAccounts":20,"hasApplicableQuota":true,"effectiveMaxActiveAccounts":5,"validFrom":"2026-01-01","validUntil":"2027-01-01","commercialValidityStatus":"VALID","mayAuthenticate":false}]},"evaluatedAt":"2026-12-02T19:50:00-06:00"}
        """;

    private static string ZeroEligibleCapacityJson() => $$"""
        {"kpiKey":"platform.contracted_capacity","status":"AVAILABLE","data":{"totalTenants":2,"tenantsWithPlan":0,"tenantsWithoutPlan":2,"tenantsWithApplicableQuota":0,"tenantsWithoutApplicableQuota":2,"totalEffectiveMaxActiveAccounts":0,"byPlan":[],"tenants":[{"tenantId":"{{T1}}","publicId":"c1","name":"Clínica 1","operationalState":"PENDIENTE_ADMIN","hasPlan":false,"planId":null,"planCode":null,"planName":null,"planMaxActiveAccounts":null,"hasApplicableQuota":false,"effectiveMaxActiveAccounts":null,"validFrom":null,"validUntil":null,"commercialValidityStatus":"NOT_ASSIGNED","mayAuthenticate":false},{"tenantId":"{{T2}}","publicId":"c2","name":"Clínica 2","operationalState":"SUSPENDIDA","hasPlan":false,"planId":null,"planCode":null,"planName":null,"planMaxActiveAccounts":null,"hasApplicableQuota":false,"effectiveMaxActiveAccounts":null,"validFrom":null,"validUntil":null,"commercialValidityStatus":"NOT_ASSIGNED","mayAuthenticate":false}]},"evaluatedAt":"2026-12-02T19:50:00-06:00"}
        """;

    private static string EnabledAccountsJson() => $$"""
        {"kpiKey":"ENABLED_ACCOUNTS_BY_TENANT","status":"AVAILABLE","data":{"totalEnabledAccounts":6,"byTenant":[{"tenantId":"{{T1}}","enabledAccounts":4},{"tenantId":"{{T2}}","enabledAccounts":2}]},"coverage":{"source":"CONFIGURED_TENANT_DATABASES","isAuthoritativeGlobal":false,"configuredTenantCount":2,"coveredTenantCount":2,"coveredTenantIds":["{{T1}}","{{T2}}"],"unavailableTenantIds":[]},"evaluatedAtGmt6":"2026-12-02T19:50:00-06:00","reason":null}
        """;

    private static string AgendaActivityJson(string? pStart, string? pEnd)
    {
        var ps = pStart is null ? "null" : $"\"{pStart}\"";
        var pe = pEnd is null ? "null" : $"\"{pEnd}\"";
        return $$$"""
        {"kpiKey":"APPOINTMENT_ACTIVITY","status":"AVAILABLE","data":{"total":3,"byStatus":{"PROGRAMADA":1,"CONFIRMADA":1,"EN_CURSO":0,"COMPLETADA":1,"CANCELADA":0,"NO_ASISTIO":0},"byTenant":[{"tenantId":"{{{T1}}}","total":2,"byStatus":{"PROGRAMADA":1,"CONFIRMADA":1,"EN_CURSO":0,"COMPLETADA":0,"CANCELADA":0,"NO_ASISTIO":0}},{"tenantId":"{{{T2}}}","total":1,"byStatus":{"PROGRAMADA":0,"CONFIRMADA":0,"EN_CURSO":0,"COMPLETADA":1,"CANCELADA":0,"NO_ASISTIO":0}}]},"coverage":{"source":"CONFIGURED_TENANT_DATABASES","isAuthoritativeGlobal":false,"configuredTenantCount":2,"coveredTenantCount":2,"coveredTenantIds":["{{{T1}}}","{{{T2}}}"],"unavailableTenantIds":[]},"evaluatedAtGmt6":"2026-12-02T20:00:00-06:00","periodStartGmt6":{{{ps}}},"periodEndGmt6":{{{pe}}},"reason":null}
        """;
    }

    private static string DocumentsConsumptionJson(string? pStart, string? pEnd)
    {
        var ps = pStart is null ? "null" : $"\"{pStart}\"";
        var pe = pEnd is null ? "null" : $"\"{pEnd}\"";
        return $$"""
        {"kpiKey":"DOCUMENT_CONSUMPTION","status":"AVAILABLE","data":{"totalDocuments":3,"totalSizeKb":514,"byTenant":[{"tenantId":"{{T1}}","totalDocuments":2,"totalSizeKb":266},{"tenantId":"{{T2}}","totalDocuments":1,"totalSizeKb":248}]},"coverage":{"source":"CONFIGURED_TENANT_DATABASES","isAuthoritativeGlobal":false,"configuredTenantCount":2,"coveredTenantCount":2,"coveredTenantIds":["{{T1}}","{{T2}}"],"unavailableTenantIds":[]},"evaluatedAtGmt6":"2026-12-02T20:02:00-06:00","periodStartGmt6":{{ps}},"periodEndGmt6":{{pe}},"reason":null}
        """;
    }

    private sealed class StubHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }
}
