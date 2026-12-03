using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Saas.Bi.IntegrationTests;

public sealed class BiApiModeTests
{
    [Fact]
    public async Task Disabled_Mode_Starts_Without_Jwt_Or_Providers_And_Exposes_Probes()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        using var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        using var ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Fact]
    public void Enabled_Mode_Without_Jwt_Public_Key_Fails_Startup()
    {
        using var factory = CreateConfiguredFactory(new Dictionary<string, string?>
        {
            ["BiApi:Enabled"] = "true",
            ["Providers:Identity:BaseUrl"] = "https://identity.internal",
            ["Providers:Platform:BaseUrl"] = "https://platform.internal",
            ["Providers:Agenda:BaseUrl"] = "https://agenda.internal",
            ["Providers:Documents:BaseUrl"] = "https://documents.internal",
            ["Providers:Clinical:BaseUrl"] = "https://clinical.internal",
            ["Providers:Billing:BaseUrl"] = "https://billing.internal"
        });

        Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
    }

    [Fact]
    public void Enabled_Mode_With_NonHttps_Provider_Url_Fails_Startup()
    {
        using var rsa = RSA.Create(2048);
        using var factory = CreateConfiguredFactory(new Dictionary<string, string?>
        {
            ["BiApi:Enabled"] = "true",
            ["Jwt:PublicKeyPem"] = rsa.ExportSubjectPublicKeyInfoPem(),
            ["Providers:Identity:BaseUrl"] = "http://identity.internal",
            ["Providers:Platform:BaseUrl"] = "https://platform.internal",
            ["Providers:Agenda:BaseUrl"] = "https://agenda.internal",
            ["Providers:Documents:BaseUrl"] = "https://documents.internal",
            ["Providers:Clinical:BaseUrl"] = "https://clinical.internal",
            ["Providers:Billing:BaseUrl"] = "https://billing.internal"
        });

        Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
    }

    [Fact]
    public async Task Enabled_Mode_With_Valid_Config_Keeps_Health_Probes_Anonymous()
    {
        using var rsa = RSA.Create(2048);
        await using var factory = CreateConfiguredFactory(new Dictionary<string, string?>
        {
            ["BiApi:Enabled"] = "true",
            ["Jwt:PublicKeyPem"] = rsa.ExportSubjectPublicKeyInfoPem(),
            ["Providers:Identity:BaseUrl"] = "https://identity.internal",
            ["Providers:Platform:BaseUrl"] = "https://platform.internal",
            ["Providers:Agenda:BaseUrl"] = "https://agenda.internal",
            ["Providers:Documents:BaseUrl"] = "https://documents.internal",
            ["Providers:Clinical:BaseUrl"] = "https://clinical.internal",
            ["Providers:Billing:BaseUrl"] = "https://billing.internal"
        });
        using var client = factory.CreateClient();

        using var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        using var ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    private static WebApplicationFactory<Program> CreateConfiguredFactory(Dictionary<string, string?> settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        });
}
