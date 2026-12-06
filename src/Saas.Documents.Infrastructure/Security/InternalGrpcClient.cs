using System.Text;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;


namespace Saas.Documents.Infrastructure.Security;

internal sealed class InternalGrpcClient<TProvider> : IDisposable
{
    private readonly string serviceKey;
    private readonly TimeSpan timeout;
    public GrpcChannel Channel { get; }

    public InternalGrpcClient(IConfigurationSection section, ILogger logger)
    {
        var address = section["GrpcAddress"];
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.AbsolutePath != "/")
        {
            throw new InvalidOperationException($"Configure {section.Path}:GrpcAddress with an HTTPS origin.");
        }

        var keyFile = section["InternalServiceKeyFilePath"];
        var inlineKey = section["InternalServiceKey"];
        if (!string.IsNullOrWhiteSpace(keyFile) && !string.IsNullOrWhiteSpace(inlineKey))
        {
            throw new InvalidOperationException($"Configure only one service credential for {section.Path}.");
        }

        serviceKey = string.IsNullOrWhiteSpace(keyFile) ? inlineKey ?? string.Empty : File.ReadAllText(keyFile).Trim();
        if (Encoding.UTF8.GetByteCount(serviceKey) < 32 || serviceKey.Any(ch => ch <= ' ' || ch >= 127 || ch == ','))
        {
            throw new InvalidOperationException($"Invalid service credential for {section.Path}.");
        }

        var seconds = section.GetValue("TimeoutSeconds", 5);
        if (seconds is < 1 or > 60)
        {
            throw new InvalidOperationException($"{section.Path}:TimeoutSeconds must be between 1 and 60.");
        }

        timeout = TimeSpan.FromSeconds(seconds);
        Channel = GrpcTlsChannelFactory.CreateChannel(address!, section["ServerCaCertificatePath"], logger, requireSan: true);
    }

    public CallOptions Call(CancellationToken ct) => new(
        headers: new Metadata { { "x-internal-service-key", serviceKey } },
        deadline: DateTime.UtcNow.Add(timeout),
        cancellationToken: ct);

    public void Dispose() => Channel.Dispose();

    public static bool IsIntegrated(IConfiguration configuration, string sectionName, bool isProduction)
    {
        var mode = configuration[$"{sectionName}:Mode"] ?? "Local";
        if (string.Equals(mode, "Grpc", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (isProduction || !string.Equals(mode, "Local", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Invalid {sectionName}:Mode. Production requires Grpc.");
        }

        return false;
    }

    public static void Register(IServiceCollection services, IConfiguration configuration, string sectionName)
    {
        var transport = new InternalGrpcClient<TProvider>(
            configuration.GetSection(sectionName),
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        services.AddSingleton(_ => transport);
    }
}
