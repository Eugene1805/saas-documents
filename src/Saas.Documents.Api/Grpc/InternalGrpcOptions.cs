using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Saas.Documents.Api.Grpc;

public sealed class InternalGrpcConsumerOptions
{
    public string ServiceKeyFilePath { get; set; } = string.Empty;
}

/// <summary>
/// Configuración del listener gRPC de preparación (<c>TenantPreparationService</c>).
/// Permanece deshabilitado por defecto. Cuando se habilita exige TLS (certificado y clave PEM externos)
/// y credencial independiente por archivo para el consumidor autorizado (<c>Platform</c>).
/// </summary>
public sealed class InternalGrpcOptions
{
    public const string SectionName = "InternalGrpc";
    public const string HeaderName = "x-internal-service-key";
    public const string CorrelationIdHeaderName = "x-correlation-id";
    public const string PlatformConsumerId = "Platform";
    public const int DefaultPort = 8096;
    public const int MinimumKeyBytes = 32;
    public const int MinimumDistinctKeyBytes = 12;

    private const string ConsumersSetting = "Consumers";
    private const string ConsumerServiceKeyFilePathSetting = "ServiceKeyFilePath";

    private static readonly string[] ForbiddenRootSettings = ["InternalServiceKey", "ApiKey"];
    private static readonly string[] AuthorizedConsumerIds = [PlatformConsumerId];

    public bool Enabled { get; set; }

    public int Port { get; set; } = DefaultPort;

    public string BindAddress { get; set; } = IPAddress.Any.ToString();

    public string ServerCertificatePath { get; set; } = string.Empty;

    public string ServerPrivateKeyPath { get; set; } = string.Empty;

    public Dictionary<string, InternalGrpcConsumerOptions> Consumers { get; set; } = new(StringComparer.Ordinal);

    internal IReadOnlyList<string> ForbiddenRootKeysDetected { get; private set; } = [];

    internal IReadOnlyList<string> UnrecognizedConsumerSettings { get; private set; } = [];

    public static InternalGrpcOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(SectionName);
        var options = new InternalGrpcOptions();
        section.Bind(options);

        options.ForbiddenRootKeysDetected = ForbiddenRootSettings
            .Where(key => section.GetSection(key).Exists())
            .ToArray();

        options.UnrecognizedConsumerSettings = section.GetSection(ConsumersSetting)
            .GetChildren()
            .SelectMany(consumer => consumer.GetChildren()
                .Where(setting => !string.Equals(setting.Key, ConsumerServiceKeyFilePathSetting, StringComparison.Ordinal))
                .Select(setting => $"{consumer.Key}:{setting.Key}"))
            .ToArray();

        return options;
    }

    public LoadedInternalGrpcMaterial? ValidateAndLoadMaterial(int httpPort, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);

        if (!Enabled)
        {
            return null;
        }

        ValidatePortAndBindAddress(httpPort, out var bindIp);
        ValidateConsumersConfiguration();

        var consumerFingerprints = LoadConsumerFingerprints();
        var serverCertificate = InternalGrpcServerCertificateLoader.Load(this, timeProvider);
        try
        {
            return new LoadedInternalGrpcMaterial(bindIp, Port, serverCertificate, consumerFingerprints);
        }
        catch
        {
            serverCertificate.Dispose();
            ZeroFingerprints(consumerFingerprints);
            throw;
        }
    }

    private void ValidatePortAndBindAddress(int httpPort, out IPAddress bindIp)
    {
        if (Port is < 1 or > 65535)
        {
            throw new InvalidOperationException(
                $"InternalGrpc:Port must be between 1 and 65535 (received {Port}).");
        }

        if (Port == httpPort)
        {
            throw new InvalidOperationException(
                $"InternalGrpc:Port ({Port}) must be separated from HTTP port ({httpPort}).");
        }

        if (!IPAddress.TryParse(BindAddress, out var parsedIp))
        {
            throw new InvalidOperationException("InternalGrpc:BindAddress must be a valid IP address.");
        }

        bindIp = parsedIp;
    }

    private void ValidateConsumersConfiguration()
    {
        if (ForbiddenRootKeysDetected.Count > 0)
        {
            throw new InvalidOperationException(
                $"InternalGrpc:{string.Join(", InternalGrpc:", ForbiddenRootKeysDetected)} is not supported. " +
                $"Configure an external file path via InternalGrpc:{ConsumersSetting}:{PlatformConsumerId}:{ConsumerServiceKeyFilePathSetting}.");
        }

        if (UnrecognizedConsumerSettings.Count > 0)
        {
            throw new InvalidOperationException(
                $"InternalGrpc:{ConsumersSetting} contains unsupported consumer settings; only '{ConsumerServiceKeyFilePathSetting}' is permitted.");
        }

        if (Consumers.Count == 0)
        {
            throw new InvalidOperationException(
                $"InternalGrpc:{ConsumersSetting} must configure '{PlatformConsumerId}'.");
        }

        foreach (var consumerId in Consumers.Keys)
        {
            if (!AuthorizedConsumerIds.Contains(consumerId, StringComparer.Ordinal))
            {
                throw new InvalidOperationException(
                    $"InternalGrpc:{ConsumersSetting} contains an unknown consumer identifier '{consumerId}'; allowed: {string.Join(", ", AuthorizedConsumerIds)}.");
            }
        }
    }

    private (string ConsumerId, byte[] Fingerprint)[] LoadConsumerFingerprints()
    {
        var list = new List<(string ConsumerId, byte[] Fingerprint)>(Consumers.Count);
        try
        {
            foreach (var (consumerId, consumer) in Consumers.OrderBy(e => e.Key, StringComparer.Ordinal))
            {
                var settingName = $"InternalGrpc:{ConsumersSetting}:{consumerId}:{ConsumerServiceKeyFilePathSetting}";
                var fullPath = ResolveReadableKeyFile(consumer?.ServiceKeyFilePath, settingName);
                var fingerprint = ReadAndHashKeyFile(fullPath, settingName);
                list.Add((consumerId, fingerprint));
            }

            return list.ToArray();
        }
        catch
        {
            ZeroFingerprints(list);
            throw;
        }
    }

    internal static string ResolveReadableKeyFile(string? rawPath, string settingName)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || rawPath.Contains("..", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{settingName} must be a valid file path without parent directory traversal.");
        }

        var fullPath = Path.GetFullPath(rawPath.Trim());
        if (!File.Exists(fullPath))
        {
            throw new InvalidOperationException($"{settingName} file does not exist.");
        }

        return fullPath;
    }

    private static byte[] ReadAndHashKeyFile(string fullPath, string settingName)
    {
        string rawKey;
        try
        {
            rawKey = File.ReadAllText(fullPath, Encoding.UTF8).Trim();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            throw new InvalidOperationException($"{settingName} could not be read.", ex);
        }

        var keyBytes = Encoding.UTF8.GetBytes(rawKey);
        try
        {
            if (keyBytes.Length < MinimumKeyBytes)
            {
                throw new InvalidOperationException(
                    $"{settingName} must contain at least {MinimumKeyBytes} UTF-8 bytes.");
            }

            if (keyBytes.Distinct().Count() < MinimumDistinctKeyBytes)
            {
                throw new InvalidOperationException(
                    $"{settingName} does not contain sufficient character diversity.");
            }

            return SHA256.HashData(keyBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyBytes);
        }
    }

    internal static void ZeroFingerprints(IEnumerable<(string ConsumerId, byte[] Fingerprint)> entries)
    {
        foreach (var (_, fingerprint) in entries)
        {
            CryptographicOperations.ZeroMemory(fingerprint);
        }
    }
}

public sealed class LoadedInternalGrpcMaterial : IDisposable
{
    private readonly (string ConsumerId, byte[] Fingerprint)[] _consumerFingerprints;

    internal LoadedInternalGrpcMaterial(
        IPAddress bindAddress,
        int port,
        X509Certificate2 serverCertificate,
        (string ConsumerId, byte[] Fingerprint)[] consumerFingerprints)
    {
        BindAddress = bindAddress;
        Port = port;
        ServerCertificate = serverCertificate;
        _consumerFingerprints = consumerFingerprints;
    }

    public IPAddress BindAddress { get; }
    public int Port { get; }
    public X509Certificate2 ServerCertificate { get; }

    internal IReadOnlyList<(string ConsumerId, byte[] Fingerprint)> ConsumerFingerprints => _consumerFingerprints;

    public void Dispose()
    {
        ServerCertificate.Dispose();
        InternalGrpcOptions.ZeroFingerprints(_consumerFingerprints);
    }
}
