using Saas.Documents.Domain.Entities;

namespace Saas.Documents.Application.Ports;

public interface IDocumentRepository
{
    Task<ClinicalStudyDocument?> GetByIdAsync(
        Guid tenantId,
        Guid documentId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ClinicalStudyDocument>> ListAsync(
        Guid tenantId,
        IReadOnlySet<Guid> authorizedPatientIds,
        Guid? uploadedByAccountIdFilter,
        Guid? recordIdFilter,
        Guid? patientIdFilter,
        Guid? encounterIdFilter,
        CancellationToken cancellationToken = default);

    Task AddAsync(
        ClinicalStudyDocument document,
        CancellationToken cancellationToken = default);

    Task RecordAuditEventAsync(
        DocumentAccessAuditEvent auditEvent,
        CancellationToken cancellationToken = default);

    Task<(int TotalDocuments, long TotalSizeKb)> GetPlatformConsumptionAsync(
        DateTimeOffset? fromUtc,
        DateTimeOffset? toExclusiveUtc,
        CancellationToken cancellationToken = default);
}
