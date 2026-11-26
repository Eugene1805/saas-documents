namespace Saas.Documents.Application.Ports;

public interface ITenantDatabaseMigratorPort
{
    Task EnsureMigratedAsync(Guid tenantId, CancellationToken cancellationToken = default);
}
