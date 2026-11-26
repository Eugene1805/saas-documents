namespace Saas.Documents.Infrastructure.Persistence.Tenancy;

public interface ITenantDocumentsDbContextFactory
{
    DocumentsDbContext CreateDbContext(Guid tenantId);
}
