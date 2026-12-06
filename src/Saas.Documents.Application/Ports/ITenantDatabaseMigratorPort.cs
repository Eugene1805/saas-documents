namespace Saas.Documents.Application.Ports;

public interface ITenantDatabaseMigratorPort
{
    Task<string> PrepareAsync(Guid tenantId, Guid operationId, CancellationToken cancellationToken = default);

    Task EnsureMigratedAsync(Guid tenantId, CancellationToken cancellationToken = default);

    Task VerifyBoundTenantAsync(Guid tenantId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
