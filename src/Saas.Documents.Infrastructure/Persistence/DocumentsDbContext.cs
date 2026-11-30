using Microsoft.EntityFrameworkCore;
using Saas.Documents.Domain.Entities;

namespace Saas.Documents.Infrastructure.Persistence;

public sealed class DocumentsDbContext(DbContextOptions<DocumentsDbContext> options) : DbContext(options)
{
    public DbSet<ClinicalStudyDocument> Documents => Set<ClinicalStudyDocument>();
    public DbSet<DocumentAccessAuditEvent> AuditEvents => Set<DocumentAccessAuditEvent>();
    public DbSet<DocumentBlobRecord> Blobs => Set<DocumentBlobRecord>();
    public DbSet<TenantMetadataRow> TenantMetadata => Set<TenantMetadataRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("documents");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DocumentsDbContext).Assembly);
    }
}
