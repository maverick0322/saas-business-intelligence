using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace Saas.Bi.IntegrationTests;

public sealed class HealthAndHostTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false
    });

    [Fact]
    public async Task Live_Probe_Returns_Healthy_ProcessOnly_Contract()
    {
        using var response = await _client.GetAsync("/health/live", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;

        Assert.Equal(4, root.EnumerateObject().Count());
        Assert.Equal("Healthy", root.GetProperty("status").GetString());
        Assert.Equal("saas-business-intelligence", root.GetProperty("service").GetString());
        Assert.Equal("live", root.GetProperty("probe").GetString());
        Assert.Equal("process-only", root.GetProperty("scope").GetString());
    }

    [Fact]
    public async Task Ready_Probe_Returns_Healthy_ProcessOnly_Contract()
    {
        using var response = await _client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;

        Assert.Equal(4, root.EnumerateObject().Count());
        Assert.Equal("Healthy", root.GetProperty("status").GetString());
        Assert.Equal("saas-business-intelligence", root.GetProperty("service").GetString());
        Assert.Equal("ready", root.GetProperty("probe").GetString());
        Assert.Equal("process-only", root.GetProperty("scope").GetString());
    }

    [Theory]
    [InlineData("/v1/bi/platform/dashboard")]
    [InlineData("/v1/bi/clinic/dashboard")]
    [InlineData("/weatherforecast")]
    public async Task Future_Or_Sample_Endpoints_Are_Not_Exposed_In_Bi01(string path)
    {
        using var response = await _client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Unknown_Route_Returns_NotFound_Without_Internal_Details()
    {
        using var response = await _client.GetAsync("/ruta-inexistente", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("Exception", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("StackTrace", body, StringComparison.OrdinalIgnoreCase);
    }
}
