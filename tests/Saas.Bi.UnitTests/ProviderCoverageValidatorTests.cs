using System.Text.Json;
using Saas.Bi.Api.Integrations;
using Xunit;

namespace Saas.Bi.UnitTests;

public sealed class ProviderCoverageValidatorTests
{
    private static readonly Guid T1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid T2 = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid T3 = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact]
    public void Valid_Coverage_Passes_Parsing_And_Universe_Check()
    {
        var json = $$"""
        {
          "source": "CONFIGURED_TENANT_DATABASES",
          "isAuthoritativeGlobal": false,
          "configuredTenantCount": 2,
          "coveredTenantCount": 2,
          "coveredTenantIds": ["{{T1}}", "{{T2}}"],
          "unavailableTenantIds": []
        }
        """;

        using var doc = JsonDocument.Parse(json);
        Assert.True(ProviderCoverageValidator.TryParse(doc.RootElement, out var coverage));
        Assert.NotNull(coverage);

        var known = new HashSet<Guid> { T1, T2 };
        var valid = ProviderCoverageValidator.IsAvailableCoverageValid(coverage, [T1, T2], known, known);
        Assert.True(valid);
    }

    [Theory]
    [InlineData("""{"source":"OTHER","isAuthoritativeGlobal":false,"configuredTenantCount":1,"coveredTenantCount":1,"coveredTenantIds":["11111111-1111-1111-1111-111111111111"],"unavailableTenantIds":[]}""")]
    [InlineData("""{"source":"CONFIGURED_TENANT_DATABASES","isAuthoritativeGlobal":true,"configuredTenantCount":1,"coveredTenantCount":1,"coveredTenantIds":["11111111-1111-1111-1111-111111111111"],"unavailableTenantIds":[]}""")]
    [InlineData("""{"source":"CONFIGURED_TENANT_DATABASES","isAuthoritativeGlobal":false,"configuredTenantCount":1,"coveredTenantCount":1,"coveredTenantIds":["11111111-1111-1111-1111-111111111111"],"unavailableTenantIds":["11111111-1111-1111-1111-111111111111"]}""")]
    [InlineData("""{"source":"CONFIGURED_TENANT_DATABASES","isAuthoritativeGlobal":false,"configuredTenantCount":2,"coveredTenantCount":1,"coveredTenantIds":["11111111-1111-1111-1111-111111111111"],"unavailableTenantIds":[]}""")]
    [InlineData("""{"source":"CONFIGURED_TENANT_DATABASES","isAuthoritativeGlobal":false,"configuredTenantCount":2,"coveredTenantCount":2,"coveredTenantIds":["11111111-1111-1111-1111-111111111111","11111111-1111-1111-1111-111111111111"],"unavailableTenantIds":[]}""")]
    public void Malformed_Or_Inconsistent_Coverage_Fails_Parsing(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.False(ProviderCoverageValidator.TryParse(doc.RootElement, out _));
    }

    [Fact]
    public void Missing_Required_Tenant_Or_Unknown_Tenant_Fails_Available_Check()
    {
        var coverage = new ProviderCoverageDto(
            ProviderCoverageValidator.ExpectedSource,
            false,
            1,
            1,
            [T1],
            []);

        var known = new HashSet<Guid> { T1, T2 };
        Assert.False(ProviderCoverageValidator.IsAvailableCoverageValid(coverage, [T1], known, known));

        var onlyT2Known = new HashSet<Guid> { T2 };
        Assert.False(ProviderCoverageValidator.IsAvailableCoverageValid(coverage, [T1], onlyT2Known, new HashSet<Guid> { T1 }));

        var withUnavailable = new ProviderCoverageDto(
            ProviderCoverageValidator.ExpectedSource,
            false,
            2,
            1,
            [T1],
            [T3]);
        Assert.False(ProviderCoverageValidator.IsAvailableCoverageValid(withUnavailable, [T1], new HashSet<Guid> { T1, T3 }, new HashSet<Guid> { T1 }));
    }
}
