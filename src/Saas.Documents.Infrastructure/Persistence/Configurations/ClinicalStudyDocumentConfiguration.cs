using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Saas.Documents.Domain.Entities;

namespace Saas.Documents.Infrastructure.Persistence.Configurations;

internal sealed class ClinicalStudyDocumentConfiguration : IEntityTypeConfiguration<ClinicalStudyDocument>
{
    public void Configure(EntityTypeBuilder<ClinicalStudyDocument> builder)
    {
        builder.ToTable("clinical_study_documents");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(x => x.TenantId).HasColumnName("tenant_id").IsRequired();
        builder.Property(x => x.RecordId).HasColumnName("record_id").IsRequired();
        builder.Property(x => x.PatientId).HasColumnName("patient_id").IsRequired();
        builder.Property(x => x.EncounterId).HasColumnName("encounter_id");
        builder.Property(x => x.Title).HasColumnName("title").HasMaxLength(200).IsRequired();
        builder.Property(x => x.FileName).HasColumnName("file_name").HasMaxLength(255).IsRequired();
        builder.Property(x => x.ContentType).HasColumnName("content_type").HasMaxLength(100).IsRequired();
        builder.Property(x => x.FileSizeBytes).HasColumnName("file_size_bytes").IsRequired();
        builder.Property(x => x.FileSizeKb).HasColumnName("file_size_kb").IsRequired();
        builder.Property(x => x.Sha256Hex).HasColumnName("sha256_hex").HasMaxLength(64).IsRequired();
        builder.Property(x => x.PreviewNote).HasColumnName("preview_note").HasMaxLength(500);
        builder.Property(x => x.UploadedByAccountId).HasColumnName("uploaded_by_account_id").IsRequired();
        builder.Property(x => x.UploadedByName).HasColumnName("uploaded_by_name").HasMaxLength(200).IsRequired();
        builder.Property(x => x.UploadedByRole).HasColumnName("uploaded_by_role").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(x => x.UploadedAtUtc).HasColumnName("uploaded_at_utc").IsRequired();

        builder.HasMany(x => x.AuditEvents)
            .WithOne()
            .HasForeignKey(e => e.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(x => x.AuditEvents).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(x => new { x.TenantId, x.RecordId, x.UploadedAtUtc })
            .HasDatabaseName("ix_documents_tenant_record_uploaded");
        builder.HasIndex(x => new { x.TenantId, x.PatientId })
            .HasDatabaseName("ix_documents_tenant_patient");
        builder.HasIndex(x => new { x.TenantId, x.UploadedByAccountId })
            .HasDatabaseName("ix_documents_tenant_uploader");
    }
}
