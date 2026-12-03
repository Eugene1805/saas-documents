using Saas.Documents.Application.Ports;
using Saas.Documents.Domain.Entities;
using Saas.Documents.Domain.ValueObjects;
using Saas.Documents.Infrastructure.Persistence;

namespace Saas.Documents.UnitTests;

internal sealed class FakeClock(DateTimeOffset utcNow) : IClockPort
{
    public DateTimeOffset UtcNow { get; set; } = utcNow;
}

internal sealed class InMemoryDocumentStore : IDocumentRepository, IDocumentBinaryStoragePort
{
    public List<ClinicalStudyDocument> Documents { get; } = [];
    public Dictionary<Guid, byte[]> Blobs { get; } = [];

    public Task<ClinicalStudyDocument?> GetByIdAsync(
        Guid tenantId,
        Guid documentId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Documents.FirstOrDefault(d => d.TenantId == tenantId && d.Id == documentId));

    public Task<IReadOnlyList<ClinicalStudyDocument>> ListAsync(
        Guid tenantId,
        IReadOnlySet<Guid> authorizedPatientIds,
        Guid? uploadedByAccountIdFilter,
        Guid? recordIdFilter,
        Guid? patientIdFilter,
        Guid? encounterIdFilter,
        CancellationToken cancellationToken = default)
    {
        var list = Documents
            .Where(d => d.TenantId == tenantId && authorizedPatientIds.Contains(d.PatientId))
            .Where(d => uploadedByAccountIdFilter is null || d.UploadedByAccountId == uploadedByAccountIdFilter.Value)
            .Where(d => recordIdFilter is null || d.RecordId == recordIdFilter.Value)
            .Where(d => patientIdFilter is null || d.PatientId == patientIdFilter.Value)
            .Where(d => encounterIdFilter is null || d.EncounterId == encounterIdFilter.Value)
            .OrderByDescending(d => d.UploadedAtUtc)
            .ToList();

        return Task.FromResult<IReadOnlyList<ClinicalStudyDocument>>(list);
    }

    public Task AddAsync(ClinicalStudyDocument document, CancellationToken cancellationToken = default)
    {
        Documents.Add(document);
        return Task.CompletedTask;
    }

    public Task RecordAuditEventAsync(DocumentAccessAuditEvent auditEvent, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task SavePdfAsync(
        Guid tenantId,
        Guid documentId,
        ReadOnlyMemory<byte> pdfBytes,
        CancellationToken cancellationToken = default)
    {
        Blobs[documentId] = pdfBytes.ToArray();
        return Task.CompletedTask;
    }

    public Task<byte[]?> GetPdfBytesAsync(
        Guid tenantId,
        Guid documentId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(Blobs.TryGetValue(documentId, out var bytes) ? bytes : null);

    public Task<(int TotalDocuments, long TotalSizeKb)> GetPlatformConsumptionAsync(
        DateTimeOffset? fromUtc,
        DateTimeOffset? toExclusiveUtc,
        CancellationToken cancellationToken = default)
    {
        var q = Documents.AsEnumerable();
        if (fromUtc is DateTimeOffset s) q = q.Where(d => d.UploadedAtUtc >= s);
        if (toExclusiveUtc is DateTimeOffset e) q = q.Where(d => d.UploadedAtUtc < e);
        var filtered = q.ToList();
        return Task.FromResult((filtered.Count, filtered.Sum(d => (long)d.FileSizeKb)));
    }

    public List<Guid> ConfiguredTenantIds { get; } = [Guid.Parse("11111111-1111-1111-1111-111111111111")];
    public List<Guid> UnavailableTenantIds { get; } = [];

    public Task<PlatformDocumentConsumptionSnapshot> GetPlatformConsumptionByTenantAsync(
        DateTimeOffset? fromUtc,
        DateTimeOffset? toExclusiveUtc,
        CancellationToken cancellationToken = default)
    {
        var tenantIds = ConfiguredTenantIds.Distinct().OrderBy(id => id).ToList();
        var covered = new List<TenantDocumentConsumptionCount>();
        var unavailable = new List<Guid>();

        foreach (var tid in tenantIds)
        {
            if (UnavailableTenantIds.Contains(tid))
            {
                unavailable.Add(tid);
                continue;
            }

            var q = Documents.Where(d => d.TenantId == tid);
            if (fromUtc is DateTimeOffset s) q = q.Where(d => d.UploadedAtUtc >= s);
            if (toExclusiveUtc is DateTimeOffset e) q = q.Where(d => d.UploadedAtUtc < e);
            var filtered = q.ToList();
            covered.Add(new TenantDocumentConsumptionCount(tid, filtered.LongCount(), filtered.Sum(d => (long)d.FileSizeKb)));
        }

        return Task.FromResult(new PlatformDocumentConsumptionSnapshot(covered, unavailable));
    }
}

internal sealed class StubTenantAccessStatePort : ITenantAccessStatePort
{
    public bool Unavailable { get; set; }
    public TenantState NorteState { get; set; } = TenantState.ACTIVA;

    public Task<TenantLookupResult> GetTenantStateAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        if (Unavailable)
        {
            return Task.FromResult(TenantLookupResult.Unavailable());
        }

        if (tenantId == DocumentsDbInitializer.NorteTenantId)
        {
            return Task.FromResult(TenantLookupResult.Found(new TenantAccessSnapshot(tenantId, NorteState)));
        }

        if (tenantId == DocumentsDbInitializer.ValleTenantId)
        {
            return Task.FromResult(TenantLookupResult.Found(new TenantAccessSnapshot(tenantId, TenantState.SUSPENDIDA)));
        }

        return Task.FromResult(TenantLookupResult.NotFound());
    }
}

internal sealed class StubDocumentAccessControlPort : IDocumentAccessControlPort
{
    public bool Unavailable { get; set; }
    public bool AuxiliaryCanUploadOrdinary { get; set; } = true;
    public HashSet<Guid> ExceptionalUploadPatients { get; } = [DocumentsDbInitializer.Pat0104Id];

    public Task<DocumentAccessResult> EvaluateDocumentAccessAsync(
        Guid actorAccountId,
        Guid tenantId,
        OrgRole actorRole,
        Guid patientId,
        Guid? recordId,
        Guid? encounterId,
        DocumentAccessOperation operation,
        CancellationToken cancellationToken = default)
    {
        if (Unavailable)
        {
            return Task.FromResult(DocumentAccessResult.Unavailable());
        }

        Guid? expectedRecord = patientId switch
        {
            var p when p == DocumentsDbInitializer.Pat0101Id => DocumentsDbInitializer.Rec0101Id,
            var p when p == DocumentsDbInitializer.Pat0102Id => DocumentsDbInitializer.Rec0102Id,
            var p when p == DocumentsDbInitializer.Pat0104Id => DocumentsDbInitializer.Rec0104Id,
            _ => null,
        };

        if (expectedRecord is null || (recordId is Guid r && r != expectedRecord.Value))
        {
            return Task.FromResult(DocumentAccessResult.MissingPatient());
        }

        if (encounterId is Guid enc && enc == Guid.Empty)
        {
            return Task.FromResult(DocumentAccessResult.MissingEncounter());
        }

        if (actorRole == OrgRole.ESPECIALISTA)
        {
            if (actorAccountId == DocumentsDbInitializer.MendozaNorteAccountId && patientId == DocumentsDbInitializer.Pat0101Id)
            {
                return Task.FromResult(DocumentAccessResult.Allow(expectedRecord));
            }

            return Task.FromResult(DocumentAccessResult.Deny("NO_CLINICAL_LINK", "Sin vínculo clínico vigente."));
        }

        if (actorRole == OrgRole.AUXILIAR)
        {
            if (operation == DocumentAccessOperation.ReadStudyPdf)
            {
                return Task.FromResult(DocumentAccessResult.Deny("FORBIDDEN_DOCUMENT_READ", "Auxiliar no lee PDF."));
            }

            var inOrdinary = patientId == DocumentsDbInitializer.Pat0101Id && AuxiliaryCanUploadOrdinary;
            var hasGrant = ExceptionalUploadPatients.Contains(patientId);
            if (operation == DocumentAccessOperation.UploadStudyPdf)
            {
                return Task.FromResult(inOrdinary || hasGrant
                    ? DocumentAccessResult.Allow(expectedRecord)
                    : DocumentAccessResult.Deny("FORBIDDEN_STUDY_UPLOAD", "Sin permiso de carga."));
            }

            return Task.FromResult(patientId == DocumentsDbInitializer.Pat0101Id || hasGrant
                ? DocumentAccessResult.Allow(expectedRecord)
                : DocumentAccessResult.Deny("OUT_OF_AUXILIARY_SCOPE", "Fuera de ámbito."));
        }

        return Task.FromResult(DocumentAccessResult.Deny("FORBIDDEN_STUDY_ROLE", "Rol no autorizado."));
    }

    public Task<DocumentScopeQueryResult> GetAuthorizedScopeAsync(
        Guid actorAccountId,
        Guid tenantId,
        OrgRole actorRole,
        CancellationToken cancellationToken = default)
    {
        if (Unavailable)
        {
            return Task.FromResult(DocumentScopeQueryResult.Unavailable());
        }

        if (actorRole == OrgRole.ESPECIALISTA)
        {
            return Task.FromResult(DocumentScopeQueryResult.ForSpecialist(
                actorAccountId == DocumentsDbInitializer.MendozaNorteAccountId
                    ? new HashSet<Guid> { DocumentsDbInitializer.Pat0101Id }
                    : new HashSet<Guid>()));
        }

        var auxPatients = new HashSet<Guid> { DocumentsDbInitializer.Pat0101Id };
        foreach (var g in ExceptionalUploadPatients)
        {
            auxPatients.Add(g);
        }

        return Task.FromResult(DocumentScopeQueryResult.ForAuxiliary(auxPatients));
    }
}
