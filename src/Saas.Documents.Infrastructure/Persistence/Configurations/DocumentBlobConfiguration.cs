using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Saas.Documents.Domain.Entities;

namespace Saas.Documents.Infrastructure.Persistence.Configurations;

internal sealed class DocumentBlobConfiguration : IEntityTypeConfiguration<DocumentBlobRecord>
{
    public void Configure(EntityTypeBuilder<DocumentBlobRecord> builder)
    {
        builder.ToTable("document_blobs");

        builder.HasKey(x => x.DocumentId);
        builder.Property(x => x.DocumentId).HasColumnName("document_id").ValueGeneratedNever();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.Content).HasColumnName("content").HasColumnType("bytea").IsRequired();

        builder.HasOne<ClinicalStudyDocument>()
            .WithOne()
            .HasForeignKey<DocumentBlobRecord>(x => x.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
