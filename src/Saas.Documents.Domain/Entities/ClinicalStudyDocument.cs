using Saas.Documents.Domain.ValueObjects;

namespace Saas.Documents.Domain.Entities;

public sealed class ClinicalStudyDocument
{
    private readonly List<DocumentAccessAuditEvent> _auditEvents = [];

    private ClinicalStudyDocument() { }

    private ClinicalStudyDocument(
        Guid id,
        Guid tenantId,
        Guid recordId,
        Guid patientId,
        Guid? encounterId,
        string title,
        string fileName,
        string contentType,
        long fileSizeBytes,
        int fileSizeKb,
        string sha256Hex,
        string? previewNote,
        Guid uploadedByAccountId,
        string uploadedByName,
        OrgRole uploadedByRole,
        DateTimeOffset uploadedAtUtc)
    {
        Id = id;
        TenantId = tenantId;
        RecordId = recordId;
        PatientId = patientId;
        EncounterId = encounterId;
        Title = title;
        FileName = fileName;
        ContentType = contentType;
        FileSizeBytes = fileSizeBytes;
        FileSizeKb = fileSizeKb;
        Sha256Hex = sha256Hex;
        PreviewNote = previewNote;
        UploadedByAccountId = uploadedByAccountId;
        UploadedByName = uploadedByName;
        UploadedByRole = uploadedByRole;
        UploadedAtUtc = uploadedAtUtc.ToUniversalTime();
    }

    public Guid Id { get; private set; }
    public Guid TenantId { get; private set; }
    public Guid RecordId { get; private set; }
    public Guid PatientId { get; private set; }
    public Guid? EncounterId { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string FileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = "application/pdf";
    public long FileSizeBytes { get; private set; }
    public int FileSizeKb { get; private set; }
    public string Sha256Hex { get; private set; } = string.Empty;
    public string? PreviewNote { get; private set; }
    public Guid UploadedByAccountId { get; private set; }
    public string UploadedByName { get; private set; } = string.Empty;
    public OrgRole UploadedByRole { get; private set; }
    public DateTimeOffset UploadedAtUtc { get; private set; }

    public IReadOnlyCollection<DocumentAccessAuditEvent> AuditEvents => _auditEvents.AsReadOnly();

    public static ClinicalStudyDocument Create(
        Guid id,
        Guid tenantId,
        Guid recordId,
        Guid patientId,
        Guid? encounterId,
        string title,
        string fileName,
        long fileSizeBytes,
        int fileSizeKb,
        string sha256Hex,
        string? previewNote,
        DocumentActorContext actor,
        DateTimeOffset nowUtc)
    {
        var normalizedNow = nowUtc.ToUniversalTime();
        var doc = new ClinicalStudyDocument(
            id,
            tenantId,
            recordId,
            patientId,
            encounterId,
            title.Trim(),
            fileName.Trim(),
            "application/pdf",
            fileSizeBytes,
            fileSizeKb,
            sha256Hex,
            string.IsNullOrWhiteSpace(previewNote) ? null : previewNote.Trim(),
            actor.AccountId,
            actor.FullName,
            actor.Role,
            normalizedNow);

        doc._auditEvents.Add(new DocumentAccessAuditEvent(
            Guid.NewGuid(),
            id,
            tenantId,
            "UPLOADED",
            actor.AccountId,
            actor.FullName,
            actor.Role,
            normalizedNow));

        return doc;
    }

    public DocumentAccessAuditEvent RecordDownloadAudit(
        DocumentActorContext actor,
        DateTimeOffset nowUtc)
    {
        var evt = new DocumentAccessAuditEvent(
            Guid.NewGuid(),
            Id,
            TenantId,
            "DOWNLOADED",
            actor.AccountId,
            actor.FullName,
            actor.Role,
            nowUtc.ToUniversalTime());

        _auditEvents.Add(evt);
        return evt;
    }
}
