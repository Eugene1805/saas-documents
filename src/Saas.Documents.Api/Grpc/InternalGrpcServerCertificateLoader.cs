using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Saas.Documents.Api.Grpc;

/// <summary>
/// Carga y valida al arranque el certificado de servidor (PEM) del listener gRPC interno.
/// Los certificados y claves los suministra Infraestructura fuera de Git e imágenes.
/// </summary>
internal static class InternalGrpcServerCertificateLoader
{
    private const string ServerAuthenticationOid = "1.3.6.1.5.5.7.3.1";
    private const string SubjectAlternativeNameOid = "2.5.29.17";

    public static X509Certificate2 Load(InternalGrpcOptions options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var certPath = ResolveReadableFile(options.ServerCertificatePath, "InternalGrpc:ServerCertificatePath");
        var keyPath = ResolveReadableFile(options.ServerPrivateKeyPath, "InternalGrpc:ServerPrivateKeyPath");

        using var pemCert = CreatePemCertificate(certPath, keyPath);
        ValidateServerSuitability(pemCert, timeProvider.GetUtcNow().UtcDateTime);

        // Re-exportar/cargar vía PKCS#12 para compatibilidad consistente de Kestrel HTTP/2 TLS en Windows y Linux.
        var pkcs12Bytes = pemCert.Export(X509ContentType.Pkcs12);
        try
        {
            return X509CertificateLoader.LoadPkcs12(pkcs12Bytes, ReadOnlySpan<char>.Empty);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(pkcs12Bytes);
        }
    }

    private static string ResolveReadableFile(string? path, string settingName)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains("..", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{settingName} must be a valid file path without parent directory traversal.");
        }

        var fullPath = Path.GetFullPath(path.Trim());
        if (!File.Exists(fullPath))
        {
            throw new InvalidOperationException($"{settingName} does not point to an existing file.");
        }

        try
        {
            using var probe = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"{settingName} is not readable (access denied).");
        }
        catch (IOException)
        {
            throw new InvalidOperationException($"{settingName} could not be read.");
        }

        return fullPath;
    }

    private static X509Certificate2 CreatePemCertificate(string certPath, string keyPath)
    {
        try
        {
            return X509Certificate2.CreateFromPemFile(certPath, keyPath);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException or IOException)
        {
            throw new InvalidOperationException(
                "InternalGrpc server certificate or private key is invalid or they do not match.",
                ex);
        }
    }

    private static void ValidateServerSuitability(X509Certificate2 certificate, DateTime utcNow)
    {
        if (!certificate.HasPrivateKey)
        {
            throw new InvalidOperationException("InternalGrpc server certificate has no usable private key.");
        }

        if (utcNow < certificate.NotBefore.ToUniversalTime())
        {
            throw new InvalidOperationException("InternalGrpc server certificate is not yet valid.");
        }

        if (utcNow > certificate.NotAfter.ToUniversalTime())
        {
            throw new InvalidOperationException("InternalGrpc server certificate has expired.");
        }

        var basicConstraints = certificate.Extensions.OfType<X509BasicConstraintsExtension>().FirstOrDefault();
        if (basicConstraints?.CertificateAuthority == true)
        {
            throw new InvalidOperationException("InternalGrpc server certificate must be an end-entity certificate, not a CA.");
        }

        RequireServerAuthenticationUsage(certificate);
        RequireSubjectAlternativeName(certificate);
    }

    private static void RequireServerAuthenticationUsage(X509Certificate2 certificate)
    {
        var keyUsage = certificate.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault();
        if (keyUsage is not null &&
            (keyUsage.KeyUsages & (X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment | X509KeyUsageFlags.KeyAgreement)) == 0)
        {
            throw new InvalidOperationException("InternalGrpc server certificate key usage does not allow TLS server authentication.");
        }

        var enhancedKeyUsage = certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault();
        var allowsServerAuth = enhancedKeyUsage is not null &&
            enhancedKeyUsage.EnhancedKeyUsages.Cast<Oid>()
                .Any(oid => string.Equals(oid.Value, ServerAuthenticationOid, StringComparison.Ordinal));

        if (!allowsServerAuth)
        {
            throw new InvalidOperationException(
                "InternalGrpc server certificate must declare Server Authentication extended key usage (1.3.6.1.5.5.7.3.1).");
        }
    }

    private static void RequireSubjectAlternativeName(X509Certificate2 certificate)
    {
        var extension = certificate.Extensions
            .Cast<X509Extension>()
            .FirstOrDefault(candidate => string.Equals(candidate.Oid?.Value, SubjectAlternativeNameOid, StringComparison.Ordinal));

        var hasName = false;
        if (extension is not null)
        {
            var san = new X509SubjectAlternativeNameExtension(extension.RawData, extension.Critical);
            hasName = san.EnumerateDnsNames().Any() || san.EnumerateIPAddresses().Any();
        }

        if (!hasName)
        {
            throw new InvalidOperationException(
                "InternalGrpc server certificate must include a Subject Alternative Name (DNS or IP).");
        }
    }
}
