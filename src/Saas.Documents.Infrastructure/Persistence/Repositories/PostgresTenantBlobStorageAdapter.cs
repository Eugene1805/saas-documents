using Microsoft.EntityFrameworkCore;
using Saas.Documents.Application.Ports;
using Saas.Documents.Infrastructure.Persistence.Tenancy;

namespace Saas.Documents.Infrastructure.Persistence.Repositories;

internal sealed class PostgresTenantBlobStorageAdapter(
    TenantDocumentsDbContextAccessor dbContextAccessor) : IDocumentBinaryStoragePort
{
    public Task<byte[]?> GetPdfBytesAsync(
        Guid tenantId,
        Guid documentId,
        CancellationToken cancellationToken = default) =>
        TenantPersistenceHelper.ExecuteAsync<byte[]?>(
            dbContextAccessor,
            tenantId,
            async dbContext => await dbContext.Blobs
                .AsNoTracking()
                .Where(b => b.TenantId == tenantId && b.DocumentId == documentId)
                .Select(b => b.Content)
                .FirstOrDefaultAsync(cancellationToken),
            cancellationToken);
}
