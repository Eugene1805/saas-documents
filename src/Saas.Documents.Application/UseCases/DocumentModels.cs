using Saas.Documents.Domain.Common;
using Saas.Documents.Domain.Entities;
using Saas.Documents.Domain.ValueObjects;

namespace Saas.Documents.Application.UseCases;

public sealed record DocumentAuditEventDto(
    Guid Id,
    string EventType,
    Guid ActorAccountId,
    string ActorName,
    string ActorRole,
    string OccurredAtGmt6);

public sealed record StudyDocumentDto(
    Guid Id,
    Guid TenantId,
    Guid RecordId,
    Guid PatientId,
    Guid? EncounterId,
    string Title,
    string FileName,
    string ContentType,
    long FileSizeBytes,
    int FileSizeKb,
    string Sha256Hex,
    string? PreviewNote,
    Guid UploadedByAccountId,
    string UploadedByName,
    string UploadedByRole,
    string UploadedAtGmt6,
    IReadOnlyList<DocumentAuditEventDto>? AuditLog = null)
{
    public static StudyDocumentDto FromDomain(ClinicalStudyDocument doc, bool includeAuditLog = false) =>
        new(
            doc.Id,
            doc.TenantId,
            doc.RecordId,
            doc.PatientId,
            doc.EncounterId,
            doc.Title,
            doc.FileName,
            doc.ContentType,
            doc.FileSizeBytes,
            doc.FileSizeKb,
            doc.Sha256Hex,
            doc.PreviewNote,
            doc.UploadedByAccountId,
            doc.UploadedByName,
            doc.UploadedByRole.ToString(),
            Gmt6Clock.FormatIsoGmt6(doc.UploadedAtUtc),
            includeAuditLog
                ? doc.AuditEvents
                    .OrderByDescending(e => e.OccurredAtUtc)
                    .Select(e => new DocumentAuditEventDto(
                        e.Id,
                        e.EventType,
                        e.ActorAccountId,
                        e.ActorName,
                        e.ActorRole.ToString(),
                        Gmt6Clock.FormatIsoGmt6(e.OccurredAtUtc)))
                    .ToList()
                : null);
}

public sealed record StudyDocumentListResponse(
    int Total,
    IReadOnlyList<StudyDocumentDto> Items);

public sealed record UploadStudyDocumentRequest(
    Guid PatientId,
    Guid? RecordId,
    Guid? EncounterId,
    string? Title,
    string? FileName,
    string? ContentType,
    string? PreviewNote,
    ReadOnlyMemory<byte> PdfBytes);

public sealed record DownloadedStudyFile(
    Guid DocumentId,
    string FileName,
    string ContentType,
    string Sha256Hex,
    byte[] Content);

public sealed record TenantDocumentConsumptionDto(
    Guid TenantId,
    long TotalDocuments,
    long TotalSizeKb);

public sealed record DocumentConsumptionDataDto(
    long TotalDocuments,
    long TotalSizeKb,
    IReadOnlyList<TenantDocumentConsumptionDto> ByTenant);

public sealed record TenantCoverageDto(
    string Source,
    bool IsAuthoritativeGlobal,
    int ConfiguredTenantCount,
    int CoveredTenantCount,
    IReadOnlyList<Guid> CoveredTenantIds,
    IReadOnlyList<Guid> UnavailableTenantIds);

public sealed record PlatformDocumentConsumptionMetricResponse(
    string KpiKey,
    string Status,
    DocumentConsumptionDataDto? Data,
    TenantCoverageDto Coverage,
    string EvaluatedAtGmt6,
    string? PeriodStartGmt6,
    string? PeriodEndGmt6,
    string? Reason);
