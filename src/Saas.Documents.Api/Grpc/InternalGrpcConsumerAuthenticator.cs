using System.Security.Cryptography;
using System.Text;
using Grpc.Core;

namespace Saas.Documents.Api.Grpc;

/// <summary>
/// Autentica al consumidor interno por posesión de <c>x-internal-service-key</c> en tiempo constante.
/// Rechaza credenciales ausentes, vacías, binarias, inválidas o duplicadas.
/// </summary>
internal sealed class InternalGrpcConsumerAuthenticator : IDisposable
{
    private readonly (string ConsumerId, byte[] Fingerprint)[] _consumers;

    internal InternalGrpcConsumerAuthenticator(IReadOnlyList<(string ConsumerId, byte[] Fingerprint)> consumers)
    {
        ArgumentNullException.ThrowIfNull(consumers);
        _consumers = consumers
            .Select(c => (c.ConsumerId, (byte[])c.Fingerprint.Clone()))
            .ToArray();
    }

    public string EnsureAuthenticated(Metadata? headers)
    {
        var presented = ReadSingleCredentialOrThrow(headers);
        var presentedBytes = Encoding.UTF8.GetBytes(presented);
        var presentedDigest = SHA256.HashData(presentedBytes);
        CryptographicOperations.ZeroMemory(presentedBytes);

        try
        {
            var matchedIndex = -1;
            for (var index = 0; index < _consumers.Length; index++)
            {
                if (CryptographicOperations.FixedTimeEquals(_consumers[index].Fingerprint, presentedDigest))
                {
                    matchedIndex = index;
                }
            }

            if (matchedIndex < 0)
            {
                throw new RpcException(new Status(
                    StatusCode.Unauthenticated,
                    "[DOCUMENTS_UNAUTHENTICATED] Missing or invalid internal service credentials."));
            }

            return _consumers[matchedIndex].ConsumerId;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(presentedDigest);
        }
    }

    private static string ReadSingleCredentialOrThrow(Metadata? headers)
    {
        if (headers is null)
        {
            throw new RpcException(new Status(
                StatusCode.Unauthenticated,
                "[DOCUMENTS_UNAUTHENTICATED] Internal service authentication header is required."));
        }

        Metadata.Entry? matched = null;
        foreach (var entry in headers)
        {
            if (!string.Equals(entry.Key, InternalGrpcOptions.HeaderName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (matched is not null)
            {
                throw new RpcException(new Status(
                    StatusCode.Unauthenticated,
                    "[DOCUMENTS_UNAUTHENTICATED] Duplicate internal service authentication headers are rejected."));
            }

            matched = entry;
        }

        if (matched is null || matched.IsBinary || string.IsNullOrWhiteSpace(matched.Value))
        {
            throw new RpcException(new Status(
                StatusCode.Unauthenticated,
                "[DOCUMENTS_UNAUTHENTICATED] Missing or invalid internal service credentials."));
        }

        return matched.Value;
    }

    public void Dispose() => InternalGrpcOptions.ZeroFingerprints(_consumers);
}
