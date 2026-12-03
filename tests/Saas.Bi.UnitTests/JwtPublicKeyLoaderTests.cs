using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Saas.Bi.Api.Security;
using Xunit;

namespace Saas.Bi.UnitTests;

public sealed class JwtPublicKeyLoaderTests
{
    [Fact]
    public void Load_With_Inline_SubjectPublicKeyInfo_Pem_Succeeds()
    {
        using var rsa = RSA.Create(2048);
        var pem = rsa.ExportSubjectPublicKeyInfoPem();
        var config = BuildConfig(new Dictionary<string, string?>
        {
            ["Jwt:PublicKeyPem"] = pem.Replace("\n", "\\n", StringComparison.Ordinal)
        });

        var key = JwtPublicKeyLoader.Load(config);

        Assert.Equal(2048, key.KeySize);
    }

    [Fact]
    public void Load_With_PublicKeyPemPath_Succeeds()
    {
        using var rsa = RSA.Create(2048);
        var tempFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(tempFile, rsa.ExportSubjectPublicKeyInfoPem());
            var config = BuildConfig(new Dictionary<string, string?>
            {
                ["Jwt:PublicKeyPemPath"] = tempFile
            });

            var key = JwtPublicKeyLoader.Load(config);

            Assert.Equal(2048, key.KeySize);
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public void Load_With_Both_Sources_Throws()
    {
        using var rsa = RSA.Create(2048);
        var pem = rsa.ExportSubjectPublicKeyInfoPem();
        var config = BuildConfig(new Dictionary<string, string?>
        {
            ["Jwt:PublicKeyPem"] = pem,
            ["Jwt:PublicKeyPemPath"] = "some-path.pem"
        });

        Assert.Throws<InvalidOperationException>(() => JwtPublicKeyLoader.Load(config));
    }

    [Fact]
    public void Load_With_No_Source_Throws()
    {
        var config = BuildConfig(new Dictionary<string, string?>());

        Assert.Throws<InvalidOperationException>(() => JwtPublicKeyLoader.Load(config));
    }

    [Theory]
    [InlineData("Jwt:SigningKey")]
    [InlineData("Jwt:PrivateKeyPem")]
    [InlineData("Jwt:RefreshTokenHmacKey")]
    public void Load_With_Forbidden_Setting_Throws(string forbiddenKey)
    {
        using var rsa = RSA.Create(2048);
        var config = BuildConfig(new Dictionary<string, string?>
        {
            ["Jwt:PublicKeyPem"] = rsa.ExportSubjectPublicKeyInfoPem(),
            [forbiddenKey] = "forbidden-secret"
        });

        Assert.Throws<InvalidOperationException>(() => JwtPublicKeyLoader.Load(config));
    }

    [Fact]
    public void Load_With_Private_Key_Pem_Throws()
    {
        using var rsa = RSA.Create(2048);
        var config = BuildConfig(new Dictionary<string, string?>
        {
            ["Jwt:PublicKeyPem"] = rsa.ExportPkcs8PrivateKeyPem()
        });

        Assert.Throws<InvalidOperationException>(() => JwtPublicKeyLoader.Load(config));
    }

    [Fact]
    public void Load_With_Multiple_Pem_Blocks_Throws()
    {
        using var rsa = RSA.Create(2048);
        var pem = rsa.ExportSubjectPublicKeyInfoPem();
        var config = BuildConfig(new Dictionary<string, string?>
        {
            ["Jwt:PublicKeyPem"] = $"{pem}\n{pem}"
        });

        Assert.Throws<InvalidOperationException>(() => JwtPublicKeyLoader.Load(config));
    }

    [Fact]
    public void Load_With_Rsa_Smaller_Than_2048_Bits_Throws()
    {
        using var rsa = RSA.Create(1024);
        var config = BuildConfig(new Dictionary<string, string?>
        {
            ["Jwt:PublicKeyPem"] = rsa.ExportSubjectPublicKeyInfoPem()
        });

        Assert.Throws<InvalidOperationException>(() => JwtPublicKeyLoader.Load(config));
    }

    private static IConfiguration BuildConfig(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
