using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace Saas.Documents.Infrastructure.Security;

public sealed class JwtPublicKeyMaterial
{
    public const int MinimumRsaKeySizeBits = 2048;
    public static readonly TimeSpan DefaultClockSkew = TimeSpan.FromSeconds(30);

    private readonly RSAParameters _publicParameters;
    private readonly string _canonicalPublicPem;

    private JwtPublicKeyMaterial(
        string issuer,
        string audience,
        string? keyId,
        RSAParameters publicParameters,
        string canonicalPublicPem)
    {
        Issuer = issuer;
        Audience = audience;
        KeyId = keyId;
        _publicParameters = publicParameters;
        _canonicalPublicPem = canonicalPublicPem;
    }

    public string Issuer { get; }
    public string Audience { get; }
    public string? KeyId { get; }

    public string ExportPublicKeyPem() => _canonicalPublicPem;

    public TokenValidationParameters CreateTokenValidationParameters()
    {
        var validationKey = new RsaSecurityKey(_publicParameters);
        if (!string.IsNullOrWhiteSpace(KeyId))
        {
            validationKey.KeyId = KeyId;
        }

        return new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = Issuer,
            ValidateAudience = true,
            ValidAudience = Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = validationKey,
            RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = DefaultClockSkew,
            RoleClaimType = "role",
        };
    }

    public static JwtPublicKeyMaterial Create(JwtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (string.IsNullOrWhiteSpace(options.Issuer))
        {
            throw new InvalidOperationException("Jwt:Issuer es obligatorio para validar tokens RS256.");
        }

        if (string.IsNullOrWhiteSpace(options.Audience))
        {
            throw new InvalidOperationException("Jwt:Audience es obligatorio para validar tokens RS256.");
        }

        var normalizedPublicPem = LoadPublicPem(options.PublicKeyPem, options.PublicKeyPemPath);

        if (normalizedPublicPem.Contains("PRIVATE KEY", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "IDENTITY-SEC-01: Los microservicios consumidores únicamente deben recibir la clave pública RSA (Jwt:PublicKeyPem), nunca una clave privada.");
        }

        using var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(normalizedPublicPem);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            throw new InvalidOperationException(
                "Jwt:PublicKeyPem/PublicKeyPemPath no contiene una clave pública RSA en formato PEM válido.",
                ex);
        }

        if (rsa.KeySize < MinimumRsaKeySizeBits)
        {
            throw new InvalidOperationException(
                $"Jwt:PublicKeyPem debe usar una clave RSA de al menos {MinimumRsaKeySizeBits} bits (actual: {rsa.KeySize} bits).");
        }

        var publicParameters = rsa.ExportParameters(includePrivateParameters: false);
        var canonicalPublicPem = NormalizePem(rsa.ExportSubjectPublicKeyInfoPem());
        var normalizedKeyId = string.IsNullOrWhiteSpace(options.KeyId) ? null : options.KeyId.Trim();

        return new JwtPublicKeyMaterial(
            options.Issuer.Trim(),
            options.Audience.Trim(),
            normalizedKeyId,
            publicParameters,
            canonicalPublicPem);
    }

    private static string LoadPublicPem(string? inlinePem, string? pemPath)
    {
        var hasInline = !string.IsNullOrWhiteSpace(inlinePem);
        var hasPath = !string.IsNullOrWhiteSpace(pemPath);

        if (hasInline && hasPath)
        {
            throw new InvalidOperationException(
                "Configura únicamente Jwt:PublicKeyPem o Jwt:PublicKeyPemPath, pero no ambos simultáneamente.");
        }

        if (!hasInline && !hasPath)
        {
            throw new InvalidOperationException(
                "Configura Jwt:PublicKeyPem o Jwt:PublicKeyPemPath con una clave pública RSA (>= 2048 bits) antes de iniciar saas-documents.");
        }

        if (hasInline)
        {
            return NormalizePem(inlinePem!);
        }

        var trimmedPath = pemPath!.Trim();
        if (!File.Exists(trimmedPath))
        {
            throw new InvalidOperationException(
                "El archivo configurado en Jwt:PublicKeyPemPath no existe o no es accesible.");
        }

        string fileContents;
        try
        {
            fileContents = File.ReadAllText(trimmedPath, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new InvalidOperationException(
                "No fue posible leer el archivo configurado en Jwt:PublicKeyPemPath.",
                ex);
        }

        var normalized = NormalizePem(fileContents);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            throw new InvalidOperationException("El archivo configurado en Jwt:PublicKeyPemPath está vacío.");
        }

        return normalized;
    }

    private static string NormalizePem(string pem) =>
        pem.Trim()
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\\n", "\n", StringComparison.Ordinal);
}
