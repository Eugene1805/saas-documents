using System.Data.Common;
using Grpc.Core;
using Saas.Documents.Application.Ports;
using Saas.Documents.Infrastructure.Persistence.Tenancy;
using Saas.Contracts.TenantPreparation.V1;

namespace Saas.Documents.Api.Grpc;

internal sealed class TenantPreparationGrpcService(
    InternalGrpcConsumerAuthenticator authenticator,
    InternalGrpcOptions options,
    ITenantDatabaseMigratorPort migrator,
    ILogger<TenantPreparationGrpcService> logger) : TenantPreparationService.TenantPreparationServiceBase
{
    public override async Task<EnsureTenantReadyResponse> EnsureTenantReady(
        EnsureTenantReadyRequest request, ServerCallContext context)
    {
        var http = context.GetHttpContext();
        if (!http.Request.IsHttps || http.Connection.LocalPort != options.Port)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "Dedicated TLS listener required."));
        }

        if (authenticator.EnsureAuthenticated(context.RequestHeaders) != InternalGrpcOptions.PlatformConsumerId)
        {
            throw new RpcException(new Status(StatusCode.PermissionDenied, "Consumer is not authorized for preparation."));
        }

        var tenant = ParseId(request.TenantId);
        var operation = ParseId(request.OperationId);
        try
        {
            var version = await migrator.PrepareAsync(tenant, operation, context.CancellationToken);
            return new EnsureTenantReadyResponse
            {
                TenantId = tenant.ToString("D"),
                OperationId = operation.ToString("D"),
                Service = "documents",
                TenantBound = true,
                MigrationVersion = version
            };
        }
        catch (TenantDatabaseUnavailableException)
        {
            throw new RpcException(new Status(StatusCode.Unavailable, "Tenant database preparation is unavailable."));
        }
        catch (DbException)
        {
            logger.LogWarning("Database provider failed during tenant preparation.");
            throw new RpcException(new Status(StatusCode.Unavailable, "Tenant database preparation is unavailable."));
        }
        catch (InvalidOperationException)
        {
            logger.LogWarning("Tenant preparation binding or migration verification failed.");
            throw new RpcException(new Status(StatusCode.FailedPrecondition, "Preparation could not verify the requested binding."));
        }
    }

    private static Guid ParseId(string value) =>
        Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty
            ? id
            : throw new RpcException(new Status(StatusCode.InvalidArgument, "Expected a non-empty UUID."));
}
