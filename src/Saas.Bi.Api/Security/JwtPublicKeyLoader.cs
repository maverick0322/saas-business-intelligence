using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace Saas.Bi.Api.Security;

internal static class JwtPublicKeyLoader
{
    private const int MinimumRsaKeySizeBits = 2048;

    private static readonly string[] ForbiddenSettings =
    [
        "Jwt:PrivateKeyPem",
        "Jwt:PrivateKeyPemPath",
        "Jwt:RefreshTokenHmacKey",
        "Jwt:SigningKey",
        "JWT_PRIVATE_KEY_PEM",
        "JWT_PRIVATE_KEY_PEM_PATH",
        "JWT_REFRESH_TOKEN_HMAC_KEY",
        "JWT_SIGNING_KEY"
    ];

    public static RsaSecurityKey Load(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (ForbiddenSettings.Any(name => !string.IsNullOrWhiteSpace(configuration[name])))
        {
            throw new InvalidOperationException(
                "BI service must not receive private JWT material, HMAC secrets, or legacy signing keys.");
        }

        var pem = ReadPublicPem(configuration);
        using var rsa = RSA.Create();
        ImportSubjectPublicKeyInfo(rsa, pem);

        if (rsa.KeySize < MinimumRsaKeySizeBits)
        {
            throw new InvalidOperationException(
                $"RSA public key must be at least {MinimumRsaKeySizeBits} bits.");
        }

        return new RsaSecurityKey(rsa.ExportParameters(includePrivateParameters: false));
    }

    private static string ReadPublicPem(IConfiguration configuration)
    {
        var inline = configuration["Jwt:PublicKeyPem"];
        var path = configuration["Jwt:PublicKeyPemPath"];
        var hasInline = !string.IsNullOrWhiteSpace(inline);
        var hasPath = !string.IsNullOrWhiteSpace(path);

        if (hasInline == hasPath)
        {
            throw new InvalidOperationException(
                "Configure exactly one JWT public key source (Jwt:PublicKeyPem or Jwt:PublicKeyPemPath).");
        }

        if (hasInline)
        {
            return inline!.Replace("\\n", "\n", StringComparison.Ordinal).Trim();
        }

        try
        {
            return File.ReadAllText(path!).Trim();
        }
        catch (UnauthorizedAccessException)
        {
            throw new InvalidOperationException("JWT public key file is not accessible.");
        }
        catch (IOException)
        {
            throw new InvalidOperationException("JWT public key file cannot be read.");
        }
    }

    private static void ImportSubjectPublicKeyInfo(RSA rsa, string pem)
    {
        if (pem.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "BI service must not receive private key material.");
        }

        if (!PemEncoding.TryFind(pem.AsSpan(), out var fields)
            || !pem[fields.Label].Equals("PUBLIC KEY", StringComparison.Ordinal)
            || fields.Location.GetOffsetAndLength(pem.Length) != (0, pem.Length))
        {
            throw new InvalidOperationException(
                "Expected a single RSA SubjectPublicKeyInfo PEM public key.");
        }

        try
        {
            var der = Convert.FromBase64String(pem[fields.Base64Data]);
            rsa.ImportSubjectPublicKeyInfo(der, out var bytesRead);
            if (bytesRead != der.Length)
            {
                throw new InvalidOperationException("Unexpected trailing public key data.");
            }
        }
        catch (FormatException)
        {
            throw new InvalidOperationException("Invalid JWT public key Base64 encoding.");
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("Invalid RSA SubjectPublicKeyInfo public key material.");
        }
    }
}
