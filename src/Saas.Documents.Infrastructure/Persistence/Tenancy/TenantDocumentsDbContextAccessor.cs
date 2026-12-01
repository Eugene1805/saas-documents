using Saas.Documents.Application.Ports;

namespace Saas.Documents.Infrastructure.Persistence.Tenancy;

internal sealed class TenantDocumentsDbContextAccessor(
    ITenantDatabaseMigratorPort databaseMigrator,
    ITenantDocumentsDbContextFactory dbContextFactory) : IAsyncDisposable, IDisposable
{
    private readonly Dictionary<Guid, DocumentsDbContext> _contexts = [];
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<DocumentsDbContext> GetDbContextAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_contexts.TryGetValue(tenantId, out var existing))
            {
                return existing;
            }

            await databaseMigrator.VerifyBoundTenantAsync(tenantId, cancellationToken);
            var created = dbContextFactory.CreateDbContext(tenantId);
            _contexts[tenantId] = created;
            return created;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        foreach (var dbContext in _contexts.Values)
        {
            dbContext.Dispose();
        }

        _contexts.Clear();
        _gate.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var dbContext in _contexts.Values)
        {
            await dbContext.DisposeAsync();
        }

        _contexts.Clear();
        _gate.Dispose();
    }
}
