using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Configuration;
using Saas.Bi.Api.Integrations;
using Saas.Bi.Api.Integrations.Identity;
using Saas.Bi.Api.Security;
using Xunit;

namespace Saas.Bi.IntegrationTests;

public sealed class IdentityAuthorizationClientTests
{
    [Fact]
    public async Task Valid_Profile_Authorizes_And_Does_Not_Log_Tokens_Or_Sensitive_Fields()
    {
        var accountId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var actor = new BiActorContext(accountId, BiRoles.AdminClinica, tenantId);
        var secretJwt = "eyJ.secret-bearer-token-value.sig";
        var logger = new InMemoryTestLogger<IdentityAuthorizationClient>();

        var payload = JsonSerializer.Serialize(new
        {
            id = accountId,
            tenantId,
            fullName = "Dra. Secret Name",
            email = "secret@clinic.local",
            role = BiRoles.AdminClinica,
            active = true,
            mustChangePassword = false
        });

        var client = CreateClient((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.OK, payload)), logger);

        var result = await client.VerifyEffectiveAuthorizationAsync(actor, secretJwt, TestContext.Current.CancellationToken);

        Assert.True(result.IsAuthorized);
        Assert.DoesNotContain(logger.Messages, m => m.Contains(secretJwt, StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Messages, m => m.Contains("secret@clinic.local", StringComparison.Ordinal));
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Dra. Secret Name", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Inactive_Account_And_Role_Or_Tenant_Mismatch_Are_Forbidden()
    {
        var accountId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var actor = new BiActorContext(accountId, BiRoles.AdminClinica, tenantId);

        var inactiveClient = CreateClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK,
            JsonSerializer.Serialize(new { id = accountId, tenantId, role = BiRoles.AdminClinica, active = false, mustChangePassword = false }))));
        var roleChangedClient = CreateClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK,
            JsonSerializer.Serialize(new { id = accountId, tenantId, role = BiRoles.Especialista, active = true, mustChangePassword = false }))));
        var tenantMismatchClient = CreateClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK,
            JsonSerializer.Serialize(new { id = accountId, tenantId = Guid.NewGuid(), role = BiRoles.AdminClinica, active = true, mustChangePassword = false }))));

        var r1 = await inactiveClient.VerifyEffectiveAuthorizationAsync(actor, "jwt", TestContext.Current.CancellationToken);
        var r2 = await roleChangedClient.VerifyEffectiveAuthorizationAsync(actor, "jwt", TestContext.Current.CancellationToken);
        var r3 = await tenantMismatchClient.VerifyEffectiveAuthorizationAsync(actor, "jwt", TestContext.Current.CancellationToken);

        Assert.Equal(EffectiveAuthorizationOutcome.Forbidden, r1.Outcome);
        Assert.Equal(BiErrorCodes.AccountDisabled, r1.ErrorCode);
        Assert.Equal(EffectiveAuthorizationOutcome.Forbidden, r2.Outcome);
        Assert.Equal(BiErrorCodes.ActorMismatch, r2.ErrorCode);
        Assert.Equal(EffectiveAuthorizationOutcome.Forbidden, r3.Outcome);
        Assert.Equal(BiErrorCodes.ActorMismatch, r3.ErrorCode);
    }

    [Theory]
    [InlineData(",\"mustChangePassword\":true", EffectiveAuthorizationOutcome.Forbidden)]
    [InlineData("", EffectiveAuthorizationOutcome.ServiceUnavailable)]
    [InlineData(",\"mustChangePassword\":\"false\"", EffectiveAuthorizationOutcome.ServiceUnavailable)]
    [InlineData(",\"mustChangePassword\":false,\"MustChangePassword\":true", EffectiveAuthorizationOutcome.ServiceUnavailable)]
    public async Task Password_Change_Status_Must_Be_A_Single_Explicit_Boolean(
        string passwordStatusField,
        EffectiveAuthorizationOutcome expected)
    {
        var actor = new BiActorContext(Guid.NewGuid(), BiRoles.SuperAdmin, null);
        var payload = $$"""{"id":"{{actor.AccountId:D}}","tenantId":null,"role":"SUPER_ADMIN","active":true{{passwordStatusField}}}""";
        var client = CreateClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, payload)));

        var result = await client.VerifyEffectiveAuthorizationAsync(actor, "jwt", TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.Outcome);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, EffectiveAuthorizationOutcome.Unauthenticated)]
    [InlineData(HttpStatusCode.Forbidden, EffectiveAuthorizationOutcome.Forbidden)]
    [InlineData(HttpStatusCode.NotFound, EffectiveAuthorizationOutcome.Forbidden)]
    [InlineData(HttpStatusCode.ServiceUnavailable, EffectiveAuthorizationOutcome.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Found, EffectiveAuthorizationOutcome.ServiceUnavailable)]
    public async Task Http_Status_Codes_Map_To_Expected_Outcomes(
        HttpStatusCode statusCode,
        EffectiveAuthorizationOutcome expected)
    {
        var actor = new BiActorContext(Guid.NewGuid(), BiRoles.SuperAdmin, null);
        var client = CreateClient((_, _) => Task.FromResult(new HttpResponseMessage(statusCode)));

        var result = await client.VerifyEffectiveAuthorizationAsync(actor, "jwt", TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.Outcome);
    }

    [Fact]
    public async Task Incomplete_Json_Malformed_Json_And_Oversized_Payload_Return_ServiceUnavailable()
    {
        var actor = new BiActorContext(Guid.NewGuid(), BiRoles.SuperAdmin, null);
        var missingActive = CreateClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK,
            $"{{\"id\":\"{actor.AccountId}\",\"tenantId\":null,\"role\":\"SUPER_ADMIN\"}}")));
        var malformed = CreateClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, "{not-json")));
        var oversized = CreateClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK,
            new string('a', 4096))), maxBytes: 1024);

        Assert.Equal(EffectiveAuthorizationOutcome.ServiceUnavailable,
            (await missingActive.VerifyEffectiveAuthorizationAsync(actor, "jwt", TestContext.Current.CancellationToken)).Outcome);
        Assert.Equal(EffectiveAuthorizationOutcome.ServiceUnavailable,
            (await malformed.VerifyEffectiveAuthorizationAsync(actor, "jwt", TestContext.Current.CancellationToken)).Outcome);
        Assert.Equal(EffectiveAuthorizationOutcome.ServiceUnavailable,
            (await oversized.VerifyEffectiveAuthorizationAsync(actor, "jwt", TestContext.Current.CancellationToken)).Outcome);
    }

    [Fact]
    public async Task Internal_Timeout_Returns_ServiceUnavailable_While_Caller_Cancellation_Propagates()
    {
        var actor = new BiActorContext(Guid.NewGuid(), BiRoles.SuperAdmin, null);
        var timeoutClient = CreateClient((_, _) => throw new TaskCanceledException("timeout"));

        var timeoutResult = await timeoutClient.VerifyEffectiveAuthorizationAsync(actor, "jwt", TestContext.Current.CancellationToken);
        Assert.Equal(EffectiveAuthorizationOutcome.ServiceUnavailable, timeoutResult.Outcome);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var cancelClient = CreateClient((_, ct) => Task.FromCanceled<HttpResponseMessage>(ct));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cancelClient.VerifyEffectiveAuthorizationAsync(actor, "jwt", cts.Token));
    }

    [Fact]
    public async Task Concurrent_Requests_From_Two_Tenants_Do_Not_Mix_Authorization_Headers()
    {
        var observedTokens = new ConcurrentBag<string?>();
        var account1 = Guid.NewGuid();
        var tenant1 = Guid.NewGuid();
        var account2 = Guid.NewGuid();
        var tenant2 = Guid.NewGuid();

        var client = CreateClient((req, _) =>
        {
            var token = req.Headers.Authorization?.Parameter;
            observedTokens.Add(token);
            var (id, tid) = token == "jwt-tenant-1" ? (account1, tenant1) : (account2, tenant2);
            return Task.FromResult(JsonResponse(HttpStatusCode.OK,
                JsonSerializer.Serialize(new { id, tenantId = tid, role = BiRoles.AdminClinica, active = true, mustChangePassword = false })));
        });

        var actor1 = new BiActorContext(account1, BiRoles.AdminClinica, tenant1);
        var actor2 = new BiActorContext(account2, BiRoles.AdminClinica, tenant2);

        var results = await Task.WhenAll(
            client.VerifyEffectiveAuthorizationAsync(actor1, "jwt-tenant-1", TestContext.Current.CancellationToken),
            client.VerifyEffectiveAuthorizationAsync(actor2, "jwt-tenant-2", TestContext.Current.CancellationToken));

        Assert.All(results, r => Assert.True(r.IsAuthorized));
        Assert.Contains("jwt-tenant-1", observedTokens);
        Assert.Contains("jwt-tenant-2", observedTokens);
    }

    [Theory]
    [MemberData(nameof(AmbiguousOrIncompletePayloads))]
    public async Task Duplicate_Ambiguous_Or_Missing_Required_Fields_Return_ServiceUnavailable_IncompatiblePayload(
        string jsonPayload)
    {
        var accountId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var tenantId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var actor = new BiActorContext(accountId, BiRoles.AdminClinica, tenantId);
        var client = CreateClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK, jsonPayload)));

        var result = await client.VerifyEffectiveAuthorizationAsync(actor, "jwt", TestContext.Current.CancellationToken);

        Assert.Equal(EffectiveAuthorizationOutcome.ServiceUnavailable, result.Outcome);
        Assert.Equal(BiErrorCodes.IdentityIncompatiblePayload, result.ErrorCode);
    }

    [Fact]
    public async Task AccountId_Mismatch_Returns_Forbidden_ActorMismatch()
    {
        var actor = new BiActorContext(Guid.NewGuid(), BiRoles.SuperAdmin, null);
        var client = CreateClient((_, _) => Task.FromResult(JsonResponse(HttpStatusCode.OK,
            JsonSerializer.Serialize(new { id = Guid.NewGuid(), tenantId = (Guid?)null, role = BiRoles.SuperAdmin, active = true, mustChangePassword = false }))));

        var result = await client.VerifyEffectiveAuthorizationAsync(actor, "jwt", TestContext.Current.CancellationToken);

        Assert.Equal(EffectiveAuthorizationOutcome.Forbidden, result.Outcome);
        Assert.Equal(BiErrorCodes.ActorMismatch, result.ErrorCode);
    }

    public static TheoryData<string> AmbiguousOrIncompletePayloads() =>
    [
        // active duplicado contradictorio
        """{"id":"11111111-1111-1111-1111-111111111111","tenantId":"22222222-2222-2222-2222-222222222222","role":"ADMIN_CLINICA","active":false,"active":true,"mustChangePassword":false}""",
        // colisión de capitalización en active
        """{"id":"11111111-1111-1111-1111-111111111111","tenantId":"22222222-2222-2222-2222-222222222222","role":"ADMIN_CLINICA","Active":false,"active":true,"mustChangePassword":false}""",
        // id duplicado/ambiguo
        """{"id":"11111111-1111-1111-1111-111111111111","Id":"99999999-9999-9999-9999-999999999999","tenantId":"22222222-2222-2222-2222-222222222222","role":"ADMIN_CLINICA","active":true,"mustChangePassword":false}""",
        // role duplicado/ambiguo
        """{"id":"11111111-1111-1111-1111-111111111111","tenantId":"22222222-2222-2222-2222-222222222222","role":"ADMIN_CLINICA","Role":"ESPECIALISTA","active":true,"mustChangePassword":false}""",
        // tenantId duplicado/ambiguo
        """{"id":"11111111-1111-1111-1111-111111111111","tenantId":"22222222-2222-2222-2222-222222222222","TenantId":"33333333-3333-3333-3333-333333333333","role":"ADMIN_CLINICA","active":true,"mustChangePassword":false}""",
        // ausencia explícita de id
        """{"tenantId":"22222222-2222-2222-2222-222222222222","role":"ADMIN_CLINICA","active":true,"mustChangePassword":false}""",
        // ausencia explícita de tenantId
        """{"id":"11111111-1111-1111-1111-111111111111","role":"ADMIN_CLINICA","active":true,"mustChangePassword":false}""",
        // ausencia explícita de role
        """{"id":"11111111-1111-1111-1111-111111111111","tenantId":"22222222-2222-2222-2222-222222222222","active":true,"mustChangePassword":false}"""
    ];

    private static IdentityAuthorizationClient CreateClient(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder,
        InMemoryTestLogger<IdentityAuthorizationClient>? logger = null,
        int maxBytes = 1_048_576)
    {
        var httpClient = new HttpClient(new StubMessageHandler(responder))
        {
            BaseAddress = new Uri("https://identity.internal")
        };
        var opts = Options.Create(new ProvidersOptions
        {
            Identity = new ProviderEndpointOptions { BaseUrl = "https://identity.internal", MaxResponseBytes = maxBytes }
        });
        return new IdentityAuthorizationClient(httpClient, opts, logger ?? new InMemoryTestLogger<IdentityAuthorizationClient>());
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
