using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Saas.Documents.Application.Ports;
using Saas.Documents.Domain.Entities;
using Saas.Documents.Infrastructure.Persistence.Tenancy;

namespace Saas.Documents.Infrastructure.Persistence.Repositories;

internal sealed class EfDocumentRepository(
    TenantDocumentsDbContextAccessor dbContextAccessor,
    ITenantConnectionResolver connectionResolver,
    ITenantDocumentsDbContextFactory isolatedFactory,
    ITenantDatabaseMigratorPort databaseMigrator,
    ILogger<EfDocumentRepository> logger) : IDocumentRepository
{
    public Task<ClinicalStudyDocument?> GetByIdAsync(
        Guid tenantId,
        Guid documentId,
        CancellationToken cancellationToken = default, IReadOnlySet<Guid>? authorizedPatientIds = null) =>
        TenantPersistenceHelper.ExecuteAsync(
            dbContextAccessor,
            tenantId,
            dbContext => dbContext.Documents
                .Include(d => d.AuditEvents)
                .Where(d => d.TenantId == tenantId && d.Id == documentId)
                .Where(d => authorizedPatientIds == null || authorizedPatientIds.Contains(d.PatientId))
                .FirstOrDefaultAsync(cancellationToken),
            cancellationToken);

    public async Task<IReadOnlyList<ClinicalStudyDocument>> ListAsync(
        Guid tenantId,
        IReadOnlySet<Guid> authorizedPatientIds,
        Guid? uploadedByAccountIdFilter,
        Guid? recordIdFilter,
        Guid? patientIdFilter,
        Guid? encounterIdFilter,
        CancellationToken cancellationToken = default)
    {
        if (authorizedPatientIds.Count == 0)
        {
            return [];
        }

        var patientList = authorizedPatientIds.ToList();

        return await TenantPersistenceHelper.ExecuteAsync(
            dbContextAccessor,
            tenantId,
            async dbContext =>
            {
                var query = dbContext.Documents
                    .AsNoTracking()
                    .Where(d => d.TenantId == tenantId && patientList.Contains(d.PatientId));

                if (uploadedByAccountIdFilter is Guid uploaderId)
                {
                    query = query.Where(d => d.UploadedByAccountId == uploaderId);
                }

                if (recordIdFilter is Guid recId)
                {
                    query = query.Where(d => d.RecordId == recId);
                }

                if (patientIdFilter is Guid patId)
                {
                    query = query.Where(d => d.PatientId == patId);
                }

                if (encounterIdFilter is Guid encId)
                {
                    query = query.Where(d => d.EncounterId == encId);
                }

                return await query
                    .OrderByDescending(d => d.UploadedAtUtc)
                    .ToListAsync(cancellationToken);
            },
            cancellationToken);
    }

    public Task AddWithPdfAsync(
        ClinicalStudyDocument document,
        ReadOnlyMemory<byte> pdfBytes,
        CancellationToken cancellationToken = default) =>
        TenantPersistenceHelper.ExecuteAsync(
            dbContextAccessor,
            document.TenantId,
            async dbContext =>
            {
                await dbContext.Documents.AddAsync(document, cancellationToken);
                await dbContext.Blobs.AddAsync(
                    new DocumentBlobRecord(document.Id, document.TenantId, pdfBytes.ToArray()),
                    cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);
            },
            cancellationToken);

    public Task RecordAuditEventAsync(
        DocumentAccessAuditEvent auditEvent,
        CancellationToken cancellationToken = default) =>
        TenantPersistenceHelper.ExecuteAsync(
            dbContextAccessor,
            auditEvent.TenantId,
            async dbContext =>
            {
                await dbContext.AuditEvents.AddAsync(auditEvent, cancellationToken);
                await dbContext.SaveChangesAsync(cancellationToken);
            },
            cancellationToken);

    public async Task<(int TotalDocuments, long TotalSizeKb)> GetPlatformConsumptionAsync(
        DateTimeOffset? fromUtc,
        DateTimeOffset? toExclusiveUtc,
        CancellationToken cancellationToken = default)
    {
        var tenantIds = connectionResolver.ListConfiguredTenantIds();
        if (tenantIds.Count == 0)
        {
            return (0, 0);
        }

        var totalCount = 0;
        var totalSizeKb = 0L;

        foreach (var tenantId in tenantIds)
        {
            var (count, kb) = await TenantPersistenceHelper.ExecuteIsolatedAsync(
                isolatedFactory,
                databaseMigrator,
                tenantId,
                async dbContext =>
                {
                    var query = dbContext.Documents.AsNoTracking().Where(d => d.TenantId == tenantId);
                    if (fromUtc is DateTimeOffset start)
                    {
                        query = query.Where(d => d.UploadedAtUtc >= start);
                    }

                    if (toExclusiveUtc is DateTimeOffset end)
                    {
                        query = query.Where(d => d.UploadedAtUtc < end);
                    }

                    var c = await query.CountAsync(cancellationToken);
                    var s = c == 0 ? 0L : await query.SumAsync(d => (long)d.FileSizeKb, cancellationToken);
                    return (c, s);
                },
                cancellationToken);

            totalCount += count;
            totalSizeKb += kb;
        }

        return (totalCount, totalSizeKb);
    }

    public async Task<PlatformDocumentConsumptionSnapshot> GetPlatformConsumptionByTenantAsync(
        DateTimeOffset? fromUtc,
        DateTimeOffset? toExclusiveUtc,
        CancellationToken cancellationToken = default)
    {
        var tenantIds = connectionResolver
            .ListConfiguredTenantIds()
            .OrderBy(id => id)
            .ToList();

        if (tenantIds.Count == 0)
        {
            return new PlatformDocumentConsumptionSnapshot([], []);
        }

        var covered = new List<TenantDocumentConsumptionCount>(tenantIds.Count);
        var unavailable = new List<Guid>();

        foreach (var tenantId in tenantIds)
        {
            try
            {
                var (count, kb) = await TenantPersistenceHelper.ExecuteIsolatedAsync(
                    isolatedFactory,
                    databaseMigrator,
                    tenantId,
                    async dbContext =>
                    {
                        var query = dbContext.Documents
                            .AsNoTracking()
                            .Where(d => d.TenantId == tenantId);

                        if (fromUtc is DateTimeOffset start)
                        {
                            query = query.Where(d => d.UploadedAtUtc >= start);
                        }

                        if (toExclusiveUtc is DateTimeOffset end)
                        {
                            query = query.Where(d => d.UploadedAtUtc < end);
                        }

                        var agg = await query
                            .GroupBy(_ => 1)
                            .Select(g => new
                            {
                                Count = g.LongCount(),
                                SizeKb = g.Sum(d => (long)d.FileSizeKb),
                            })
                            .FirstOrDefaultAsync(cancellationToken);

                        return agg is null ? (0L, 0L) : (agg.Count, agg.SizeKb);
                    },
                    cancellationToken);

                covered.Add(new TenantDocumentConsumptionCount(tenantId, count, kb));
            }
            catch (TenantDatabaseUnavailableException ex)
            {
                logger.LogWarning(
                    "Tenant database unavailable during platform document consumption aggregation. TenantId={TenantId}, ErrorCode={ErrorCode}",
                    tenantId,
                    ex.ErrorCode);
                unavailable.Add(tenantId);
            }
        }

        return new PlatformDocumentConsumptionSnapshot(covered, unavailable);
    }
}
