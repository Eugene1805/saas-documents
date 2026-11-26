using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Saas.Documents.Domain.Entities;

namespace Saas.Documents.Infrastructure.Persistence.Configurations;

internal sealed class DocumentAccessAuditEventConfiguration : IEntityTypeConfiguration<DocumentAccessAuditEvent>
{
    public void Configure(EntityTypeBuilder<DocumentAccessAuditEvent> builder)
    {
        builder.ToTable("document_access_audit");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.DocumentId).HasColumnName("document_id").IsRequired();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.EventType).HasColumnName("event_type").HasMaxLength(32).IsRequired();
        builder.Property(x => x.ActorAccountId).HasColumnName("actor_account_id").IsRequired();
        builder.Property(x => x.ActorName).HasColumnName("actor_name").HasMaxLength(200).IsRequired();
        builder.Property(x => x.ActorRole).HasColumnName("actor_role").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.OccurredAtUtc).HasColumnName("occurred_at_utc").IsRequired();

        builder.HasIndex(x => new { x.DocumentId, x.OccurredAtUtc })
            .HasDatabaseName("ix_document_audit_doc_time");
    }
}
