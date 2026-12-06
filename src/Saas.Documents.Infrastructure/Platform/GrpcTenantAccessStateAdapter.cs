using System.Globalization;
using Grpc.Core;
using Microsoft.Extensions.Logging;
using Saas.Documents.Application.Ports;
using Saas.Documents.Domain.ValueObjects;
using Saas.Documents.Infrastructure.Security;
using Saas.Contracts.PlatformIdentity.V1;
using DomainState = Saas.Documents.Domain.ValueObjects.TenantState;
using ProtoState = Saas.Contracts.PlatformIdentity.V1.TenantOperationalState;

namespace Saas.Documents.Infrastructure.Platform;

internal sealed class GrpcTenantAccessStateAdapter(
    InternalGrpcClient<TenantAccessService.TenantAccessServiceClient> transport,
    ILogger<GrpcTenantAccessStateAdapter> logger) : ITenantAccessStatePort
{
    public async Task<TenantLookupResult> GetTenantStateAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        try
        {
            var reply = await ReadAsync(transport, tenantId, cancellationToken);
            if (reply is null)
            {
                return TenantLookupResult.Unavailable();
            }

            var state = reply.State switch
            {
                ProtoState.Activa => DomainState.ACTIVA,
                ProtoState.Suspendida => DomainState.SUSPENDIDA,
                _ => DomainState.PENDIENTE_ADMIN
            };
            return TenantLookupResult.Found(new TenantAccessSnapshot(tenantId, state, reply.MayAuthenticate));
        }
        catch (RpcException ex) when (!cancellationToken.IsCancellationRequested && ex.StatusCode == StatusCode.NotFound)
        {
            return TenantLookupResult.NotFound();
        }
        catch (RpcException ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("TenantAccessService failed with {StatusCode}.", ex.StatusCode);
            return TenantLookupResult.Unavailable();
        }
    }

    internal static async Task<GetTenantAccessStateResponse?> ReadAsync(
        InternalGrpcClient<TenantAccessService.TenantAccessServiceClient> transport, Guid tenantId, CancellationToken ct)
    {
        var client = new TenantAccessService.TenantAccessServiceClient(transport.Channel);
        using var call = client.GetTenantAccessStateAsync(new GetTenantAccessStateRequest { TenantId = tenantId.ToString("D") }, transport.Call(ct));
        var reply = await call.ResponseAsync;
        return IsValid(reply, tenantId) ? reply : null;
    }

    private static bool IsValid(GetTenantAccessStateResponse reply, Guid tenantId) =>
        tenantId != Guid.Empty && Guid.TryParseExact(reply.TenantId, "D", out var returned) && returned == tenantId &&
        (reply.State is ProtoState.Activa or ProtoState.PendienteAdmin or ProtoState.Suspendida) &&
        (!reply.MayAuthenticate || reply.State == ProtoState.Activa) &&
        !string.IsNullOrWhiteSpace(reply.Slug) && !string.IsNullOrWhiteSpace(reply.Name) &&
        DateTimeOffset.TryParse(reply.EvaluatedAtGmt6, CultureInfo.InvariantCulture, DateTimeStyles.None, out var evaluatedAt) &&
        evaluatedAt.Offset == TimeSpan.FromHours(-6);
}
