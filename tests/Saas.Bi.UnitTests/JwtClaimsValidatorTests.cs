using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Saas.Bi.Api.Security;
using Xunit;

namespace Saas.Bi.UnitTests;

public sealed class JwtClaimsValidatorTests
{
    [Fact]
    public void Valid_SuperAdmin_Token_Passes()
    {
        var token = BuildRawToken(
            "{\"alg\":\"RS256\",\"typ\":\"JWT\"}",
            BuildPayloadJson(BiRoles.SuperAdmin, includeTenant: false));

        Assert.True(JwtClaimsValidator.IsValid(token));
    }

    [Fact]
    public void Valid_AdminClinica_Token_Passes()
    {
        var token = BuildRawToken(
            "{\"alg\":\"RS256\",\"typ\":\"JWT\"}",
            BuildPayloadJson(BiRoles.AdminClinica, includeTenant: true, tenantJsonValue: $"\"{Guid.NewGuid()}\""));

        Assert.True(JwtClaimsValidator.IsValid(token));
    }

    [Fact]
    public void Duplicate_Payload_Property_Fails()
    {
        var sub = Guid.NewGuid();
        var jti = Guid.NewGuid();
        var payload = $"{{\"sub\":\"{sub}\",\"sub\":\"{sub}\",\"email\":\"a@b.com\",\"jti\":\"{jti}\",\"iss\":\"saas-identity\",\"aud\":\"vital-saas\",\"role\":\"SUPER_ADMIN\",\"full_name\":\"Admin\",\"iat\":1700000000,\"nbf\":1700000000,\"exp\":1700000900}}";
        var token = BuildRawToken("{\"alg\":\"RS256\",\"typ\":\"JWT\"}", payload);

        Assert.False(JwtClaimsValidator.IsValid(token));
    }

    [Fact]
    public void SuperAdmin_With_Null_Or_Empty_TenantId_Fails()
    {
        var tokenWithNull = BuildRawToken(
            "{\"alg\":\"RS256\",\"typ\":\"JWT\"}",
            BuildPayloadJson(BiRoles.SuperAdmin, includeTenant: true, tenantJsonValue: "null"));
        var tokenWithEmpty = BuildRawToken(
            "{\"alg\":\"RS256\",\"typ\":\"JWT\"}",
            BuildPayloadJson(BiRoles.SuperAdmin, includeTenant: true, tenantJsonValue: "\"\""));

        Assert.False(JwtClaimsValidator.IsValid(tokenWithNull));
        Assert.False(JwtClaimsValidator.IsValid(tokenWithEmpty));
    }

    [Fact]
    public void AdminClinica_Without_TenantId_Fails()
    {
        var token = BuildRawToken(
            "{\"alg\":\"RS256\",\"typ\":\"JWT\"}",
            BuildPayloadJson(BiRoles.AdminClinica, includeTenant: false));

        Assert.False(JwtClaimsValidator.IsValid(token));
    }

    [Fact]
    public void Mismatched_Iat_And_Nbf_Fails()
    {
        var token = BuildRawToken(
            "{\"alg\":\"RS256\",\"typ\":\"JWT\"}",
            BuildPayloadJson(BiRoles.SuperAdmin, includeTenant: false, nbfOffset: 10));

        Assert.False(JwtClaimsValidator.IsValid(token));
    }

    [Fact]
    public void Unknown_Role_Fails()
    {
        var token = BuildRawToken(
            "{\"alg\":\"RS256\",\"typ\":\"JWT\"}",
            BuildPayloadJson("ROOT", includeTenant: false));

        Assert.False(JwtClaimsValidator.IsValid(token));
    }

    private static JsonWebToken BuildRawToken(string headerJson, string payloadJson)
    {
        var h = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(headerJson));
        var p = Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(payloadJson));
        return new JsonWebToken($"{h}.{p}.sig");
    }

    private static string BuildPayloadJson(
        string role,
        bool includeTenant,
        string tenantJsonValue = "null",
        long nbfOffset = 0)
    {
        var tenantPart = includeTenant ? $",\"tenant_id\":{tenantJsonValue}" : string.Empty;
        var iat = 1700000000L;
        return $"{{\"sub\":\"{Guid.NewGuid()}\",\"email\":\"user@vital.local\",\"jti\":\"{Guid.NewGuid()}\",\"iss\":\"saas-identity\",\"aud\":\"vital-saas\",\"role\":\"{role}\",\"full_name\":\"Test User\",\"iat\":{iat},\"nbf\":{iat + nbfOffset},\"exp\":{iat + 900}{tenantPart}}}";
    }
}
