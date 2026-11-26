using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Saas.Documents.Application.Ports;
using Saas.Documents.Domain.Entities;
using Saas.Documents.Domain.ValueObjects;
using Saas.Documents.Infrastructure.Persistence.Tenancy;

namespace Saas.Documents.Infrastructure.Persistence;

public sealed class DocumentsDbInitializer(
    ITenantDocumentsDbContextFactory tenantDbContextFactory,
    ITenantDatabaseMigratorPort tenantDatabaseMigrator,
    ITenantConnectionResolver tenantConnectionResolver,
    IConfiguration configuration)
{
    public static readonly Guid NorteTenantId = Guid.Parse("10000000-0000-0000-0000-000000000001");
    public static readonly Guid ValleTenantId = Guid.Parse("10000000-0000-0000-0000-000000000002");
    public static readonly Guid AuroraTenantId = Guid.Parse("10000000-0000-0000-0000-000000000003");
    public static readonly Guid SurTenantId = Guid.Parse("10000000-0000-0000-0000-000000000004");

    public static readonly Guid SuperAdminAccountId = Guid.Parse("20000000-0000-0000-0000-000000000001");
    public static readonly Guid AdminNorteAccountId = Guid.Parse("20000000-0000-0000-0000-000000000002");
    public static readonly Guid MendozaNorteAccountId = Guid.Parse("20000000-0000-0000-0000-000000000003");
    public static readonly Guid SalazarNorteAccountId = Guid.Parse("20000000-0000-0000-0000-000000000004");
    public static readonly Guid AuxRamirezNorteAccountId = Guid.Parse("20000000-0000-0000-0000-000000000005");
    public static readonly Guid AdminValleAccountId = Guid.Parse("20000000-0000-0000-0000-000000000007");

    public static readonly Guid Pat0101Id = Guid.Parse("30000000-0000-0000-0000-000000000101");
    public static readonly Guid Pat0102Id = Guid.Parse("30000000-0000-0000-0000-000000000102");
    public static readonly Guid Pat0103Id = Guid.Parse("30000000-0000-0000-0000-000000000103");
    public static readonly Guid Pat0104Id = Guid.Parse("30000000-0000-0000-0000-000000000104");
    public static readonly Guid Pat0201Id = Guid.Parse("30000000-0000-0000-0000-000000000201");

    public static readonly Guid Rec0101Id = Guid.Parse("35000000-0000-0000-0000-000000000101");
    public static readonly Guid Rec0102Id = Guid.Parse("35000000-0000-0000-0000-000000000102");
    public static readonly Guid Rec0103Id = Guid.Parse("35000000-0000-0000-0000-000000000103");
    public static readonly Guid Rec0104Id = Guid.Parse("35000000-0000-0000-0000-000000000104");
    public static readonly Guid Rec0201Id = Guid.Parse("35000000-0000-0000-0000-000000000201");

    public static readonly Guid Enc0101_1Id = Guid.Parse("40000000-0000-0000-0000-000000000101");
    public static readonly Guid Enc0101_2Id = Guid.Parse("40000000-0000-0000-0000-000000000102");
    public static readonly Guid Enc0102_1Id = Guid.Parse("40000000-0000-0000-0000-000000000103");
    public static readonly Guid Enc0104_1Id = Guid.Parse("40000000-0000-0000-0000-000000000104");
    public static readonly Guid Enc0101_InProgressId = Guid.Parse("40000000-0000-0000-0000-000000000105");

    public static readonly Guid SeedStudy0101Id = Guid.Parse("80000000-0000-0000-0000-000000000101");

    public async Task InitializeConfiguredTenantsAsync(
        bool isProduction,
        CancellationToken cancellationToken = default)
    {
        foreach (var tenantId in tenantConnectionResolver.ListConfiguredTenantIds())
        {
            await tenantDatabaseMigrator.EnsureMigratedAsync(tenantId, cancellationToken);
        }

        if (isProduction || !configuration.GetValue("SeedDemoData", false))
        {
            return;
        }

        if (!tenantConnectionResolver.TryResolveConnectionString(NorteTenantId, out _))
        {
            return;
        }

        await using var dbContext = tenantDbContextFactory.CreateDbContext(NorteTenantId);
        if (await dbContext.Documents.AnyAsync(cancellationToken))
        {
            return;
        }

        var samplePdfBytes = BuildSampleStudyPdf();
        var sha256 = Convert.ToHexStringLower(SHA256.HashData(samplePdfBytes));
        var auxActor = new DocumentActorContext(
            AuxRamirezNorteAccountId,
            NorteTenantId,
            OrgRole.AUXILIAR,
            "Enf. Clara Ramírez");

        var doc = ClinicalStudyDocument.Create(
            SeedStudy0101Id,
            NorteTenantId,
            Rec0101Id,
            Pat0101Id,
            Enc0101_1Id,
            "Electrocardiograma basal 12 derivaciones",
            "ecg-pat-0101.pdf",
            samplePdfBytes.Length,
            248,
            sha256,
            "Archivo PDF ficticio cargado por auxiliar con permiso en ámbito ordinario.",
            auxActor,
            DateTimeOffset.Parse("2026-11-14T11:40:00-06:00").ToUniversalTime());

        await dbContext.Documents.AddAsync(doc, cancellationToken);
        await dbContext.Blobs.AddAsync(new DocumentBlobRecord(doc.Id, NorteTenantId, samplePdfBytes), cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public static byte[] BuildSampleStudyPdf()
    {
        const string pdf =
            "%PDF-1.4\n" +
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n" +
            "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n" +
            "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> >>\nendobj\n" +
            "4 0 obj\n<< /Length 79 >>\nstream\nBT\n/F1 14 Tf\n72 720 Td\n(Vital Demo - Electrocardiograma Basal PAT-0101) Tj\nET\nendstream\nendobj\n" +
            "5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n" +
            "xref\n0 6\n0000000000 65535 f \n0000000009 00000 n \n0000000058 00000 n \n0000000115 00000 n \n0000000241 00000 n \n0000000370 00000 n \n" +
            "trailer\n<< /Size 6 /Root 1 0 R >>\nstartxref\n438\n%%EOF\n";
        return Encoding.ASCII.GetBytes(pdf);
    }
}
