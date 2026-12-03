using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Saas.Bi.Api.Security;
using Xunit;

namespace Saas.Bi.IntegrationTests;

public sealed class JwtAuthenticationIntegrationTests : IAsyncLifetime
{
    private RSA _rsa = null!;
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public ValueTask InitializeAsync()
    {
        _rsa = RSA.Create(2048);
        var publicPem = _rsa.ExportSubjectPublicKeyInfoPem();

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("BiApi:Enabled", "true");
            builder.UseSetting("Jwt:PublicKeyPem", publicPem);
            builder.UseSetting("Providers:Identity:BaseUrl", "https://identity.internal");
            builder.UseSetting("Providers:Platform:BaseUrl", "https://platform.internal");
            builder.UseSetting("Providers:Agenda:BaseUrl", "https://agenda.internal");
            builder.UseSetting("Providers:Documents:BaseUrl", "https://documents.internal");
            builder.UseSetting("Providers:Clinical:BaseUrl", "https://clinical.internal");
            builder.UseSetting("Providers:Billing:BaseUrl", "https://billing.internal");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IStartupFilter, TestAuthProbeStartupFilter>();
            });
        });

        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
        _rsa.Dispose();
    }

    [Fact]
    public async Task SuperAdmin_Valid_Token_Is_Authorized_For_Platform_And_Forbidden_For_Clinic()
    {
        var accountId = Guid.NewGuid();
        var jwt = SignRs256(BuildPayload(accountId, BiRoles.SuperAdmin, tenantId: null));

        using var okResp = await SendGetAsync("/_test/super-admin", jwt);
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);

        var actor = await okResp.Content.ReadFromJsonAsync<BiActorContext>(TestContext.Current.CancellationToken);
        Assert.NotNull(actor);
        Assert.Equal(accountId, actor.AccountId);
        Assert.Equal(BiRoles.SuperAdmin, actor.Role);
        Assert.Null(actor.TenantId);

        using var forbiddenResp = await SendGetAsync("/_test/clinic", jwt);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);
    }

    [Fact]
    public async Task AdminClinica_Valid_Token_Is_Authorized_For_Clinic_And_Ignores_Spoofed_Headers()
    {
        var accountId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var jwt = SignRs256(BuildPayload(accountId, BiRoles.AdminClinica, tenantId));

        using var req = new HttpRequestMessage(HttpMethod.Get, "/_test/clinic");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        req.Headers.Add("X-Tenant-Id", Guid.NewGuid().ToString());
        req.Headers.Add("X-User-Role", BiRoles.SuperAdmin);

        using var okResp = await _client.SendAsync(req, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);

        var actor = await okResp.Content.ReadFromJsonAsync<BiActorContext>(TestContext.Current.CancellationToken);
        Assert.NotNull(actor);
        Assert.Equal(tenantId, actor.TenantId);
        Assert.Equal(BiRoles.AdminClinica, actor.Role);

        using var forbiddenResp = await SendGetAsync("/_test/super-admin", jwt);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResp.StatusCode);
    }

    [Theory]
    [InlineData(BiRoles.Especialista)]
    [InlineData(BiRoles.Auxiliar)]
    public async Task Clinical_Staff_Roles_Receive_Forbidden_On_Both_Policies(string role)
    {
        var jwt = SignRs256(BuildPayload(Guid.NewGuid(), role, Guid.NewGuid()));

        using var resp1 = await SendGetAsync("/_test/super-admin", jwt);
        using var resp2 = await SendGetAsync("/_test/clinic", jwt);

        Assert.Equal(HttpStatusCode.Forbidden, resp1.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, resp2.StatusCode);
    }

    [Fact]
    public async Task Wrong_Signature_Is_Rejected_With_Unauthorized()
    {
        using var otherRsa = RSA.Create(2048);
        var jwt = SignRs256(BuildPayload(Guid.NewGuid(), BiRoles.SuperAdmin, null), otherRsa);

        using var resp = await SendGetAsync("/_test/super-admin", jwt);
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Hs256_And_None_Algorithms_Are_Rejected()
    {
        var payload = BuildPayload(Guid.NewGuid(), BiRoles.SuperAdmin, null);
        var payloadB64 = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(payload));

        var hsHeaderB64 = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
        var hsToken = $"{hsHeaderB64}.{payloadB64}.{Base64UrlEncoder.Encode("fake-hmac"u8.ToArray())}";

        var noneHeaderB64 = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes("{\"alg\":\"none\",\"typ\":\"JWT\"}"));
        var noneToken = $"{noneHeaderB64}.{payloadB64}.";

        using var hsResp = await SendGetAsync("/_test/super-admin", hsToken);
        using var noneResp = await SendGetAsync("/_test/super-admin", noneToken);

        Assert.Equal(HttpStatusCode.Unauthorized, hsResp.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, noneResp.StatusCode);
    }

    [Fact]
    public async Task Expired_FutureNbf_And_WrongIssuerOrAudience_Are_Rejected()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var expired = SignRs256(BuildPayload(Guid.NewGuid(), BiRoles.SuperAdmin, null, iatOffset: -1000, expDuration: 60));
        var futureNbf = SignRs256(BuildPayload(Guid.NewGuid(), BiRoles.SuperAdmin, null, iatOffset: 300, expDuration: 900));
        var badIss = SignRs256(BuildPayload(Guid.NewGuid(), BiRoles.SuperAdmin, null, issuer: "other-issuer"));
        var badAud = SignRs256(BuildPayload(Guid.NewGuid(), BiRoles.SuperAdmin, null, audience: "other-aud"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendGetAsync("/_test/super-admin", expired)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendGetAsync("/_test/super-admin", futureNbf)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendGetAsync("/_test/super-admin", badIss)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendGetAsync("/_test/super-admin", badAud)).StatusCode);
    }

    private Task<HttpResponseMessage> SendGetAsync(string path, string jwt)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        return _client.SendAsync(req, TestContext.Current.CancellationToken);
    }

    private string SignRs256(string payloadJson, RSA? keyOverride = null)
    {
        var headerJson = "{\"alg\":\"RS256\",\"typ\":\"JWT\"}";
        var signingInput =
            $"{Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(headerJson))}.{Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(payloadJson))}";
        var rsa = keyOverride ?? _rsa;
        var sig = rsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return $"{signingInput}.{Base64UrlEncoder.Encode(sig)}";
    }

    private static string BuildPayload(
        Guid sub,
        string role,
        Guid? tenantId,
        long iatOffset = 0,
        long expDuration = 900,
        string issuer = "saas-identity",
        string audience = "vital-saas")
    {
        var iat = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + iatOffset;
        var dict = new Dictionary<string, object>
        {
            ["sub"] = sub.ToString(),
            ["email"] = "admin@vital.local",
            ["jti"] = Guid.NewGuid().ToString(),
            ["iss"] = issuer,
            ["aud"] = audience,
            ["role"] = role,
            ["full_name"] = "Test Actor",
            ["iat"] = iat,
            ["nbf"] = iat,
            ["exp"] = iat + expDuration
        };

        if (tenantId is Guid t)
        {
            dict["tenant_id"] = t.ToString();
        }

        return JsonSerializer.Serialize(dict);
    }

    private sealed class TestAuthProbeStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.UseEndpoints(endpoints =>
            {
                endpoints.MapGet("/_test/super-admin", (HttpContext ctx) =>
                    ctx.TryGetBiActorContext(out var actor) ? Results.Ok(actor) : Results.Unauthorized())
                    .RequireAuthorization(BiAuthPolicies.SuperAdmin);

                endpoints.MapGet("/_test/clinic", (HttpContext ctx) =>
                    ctx.TryGetBiActorContext(out var actor) ? Results.Ok(actor) : Results.Unauthorized())
                    .RequireAuthorization(BiAuthPolicies.AdminClinica);
            });
        };
    }
}
