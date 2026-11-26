using Microsoft.EntityFrameworkCore;

namespace Saas.Documents.Infrastructure.Persistence.Tenancy;

internal sealed class NpgsqlTenantDocumentsDbContextFactory(
    TenantDataSourcePool dataSourcePool) : ITenantDocumentsDbContextFactory
{
    public DocumentsDbContext CreateDbContext(Guid tenantId)
    {
        var (_, dataSource) = dataSourcePool.GetConnection(tenantId);

        var optionsBuilder = new DbContextOptionsBuilder<DocumentsDbContext>();
        optionsBuilder.UseNpgsql(
            dataSource,
            npgsql => npgsql
                .MigrationsHistoryTable("__EFMigrationsHistory", "documents")
                .EnableRetryOnFailure());

        return new DocumentsDbContext(optionsBuilder.Options);
    }
}
