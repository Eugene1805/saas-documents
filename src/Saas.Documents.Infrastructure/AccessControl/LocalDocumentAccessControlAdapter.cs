using Microsoft.Extensions.Options;
using Saas.Documents.Application.Ports;
using Saas.Documents.Domain.ValueObjects;
using Saas.Documents.Infrastructure.Persistence;

namespace Saas.Documents.Infrastructure.AccessControl;

public sealed class AccessControlOptions
{
    public const string SectionName = "AccessControl";

    public string Mode { get; init; } = "Local";
    public HashSet<Guid> SpecialistsWithUploadPermission { get; init; } = [];
    public bool SimulateUnavailable { get; init; }
    public List<PatientDocumentScopeEntry> Patients { get; init; } = [];
    public List<AuxiliaryDocumentLinkEntry> AuxiliaryLinks { get; init; } = [];
    public List<EncounterDocumentRefEntry> Encounters { get; init; } = [];
}

public sealed class PatientDocumentScopeEntry
{
    public Guid PatientId { get; init; }
    public Guid TenantId { get; init; }
    public Guid RecordId { get; init; }
    public Guid? PrimarySpecialistId { get; init; }
    public List<Guid> TreatingSpecialistIds { get; init; } = [];
}

public sealed class AuxiliaryDocumentLinkEntry
{
    public Guid AuxiliaryAccountId { get; init; }
    public Guid TenantId { get; init; }
    public List<Guid> LinkedSpecialistIds { get; init; } = [];
}

public sealed class EncounterDocumentRefEntry
{
    public Guid EncounterId { get; init; }
    public Guid TenantId { get; init; }
    public Guid RecordId { get; init; }
    public Guid PatientId { get; init; }
}

internal sealed class LocalDocumentAccessControlAdapter(
    IOptions<AccessControlOptions> optionsAccessor) : IDocumentAccessControlPort
{
    private static readonly IReadOnlyList<PatientDocumentScopeEntry> DefaultPatients =
    [
        new()
        {
            PatientId = DocumentsDbInitializer.Pat0101Id,
            TenantId = DocumentsDbInitializer.NorteTenantId,
            RecordId = DocumentsDbInitializer.Rec0101Id,
            PrimarySpecialistId = DocumentsDbInitializer.MendozaNorteAccountId,
            TreatingSpecialistIds = [DocumentsDbInitializer.SalazarNorteAccountId],
        },
        new()
        {
            PatientId = DocumentsDbInitializer.Pat0102Id,
            TenantId = DocumentsDbInitializer.NorteTenantId,
            RecordId = DocumentsDbInitializer.Rec0102Id,
            PrimarySpecialistId = DocumentsDbInitializer.SalazarNorteAccountId,
        },
        new()
        {
            PatientId = DocumentsDbInitializer.Pat0103Id,
            TenantId = DocumentsDbInitializer.NorteTenantId,
            RecordId = DocumentsDbInitializer.Rec0103Id,
            PrimarySpecialistId = null,
        },
        new()
        {
            PatientId = DocumentsDbInitializer.Pat0104Id,
            TenantId = DocumentsDbInitializer.NorteTenantId,
            RecordId = DocumentsDbInitializer.Rec0104Id,
            PrimarySpecialistId = DocumentsDbInitializer.SalazarNorteAccountId,
        },
        new()
        {
            PatientId = DocumentsDbInitializer.Pat0201Id,
            TenantId = DocumentsDbInitializer.ValleTenantId,
            RecordId = DocumentsDbInitializer.Rec0201Id,
            PrimarySpecialistId = DocumentsDbInitializer.MendozaNorteAccountId,
        },
    ];

    private static readonly IReadOnlyList<AuxiliaryDocumentLinkEntry> DefaultAuxiliaryLinks =
    [
        new()
        {
            AuxiliaryAccountId = DocumentsDbInitializer.AuxRamirezNorteAccountId,
            TenantId = DocumentsDbInitializer.NorteTenantId,
            LinkedSpecialistIds = [DocumentsDbInitializer.MendozaNorteAccountId],
        },
    ];

    private static readonly IReadOnlyList<EncounterDocumentRefEntry> DefaultEncounters =
    [
        new() { EncounterId = DocumentsDbInitializer.Enc0101_1Id, TenantId = DocumentsDbInitializer.NorteTenantId, RecordId = DocumentsDbInitializer.Rec0101Id, PatientId = DocumentsDbInitializer.Pat0101Id },
        new() { EncounterId = DocumentsDbInitializer.Enc0101_2Id, TenantId = DocumentsDbInitializer.NorteTenantId, RecordId = DocumentsDbInitializer.Rec0101Id, PatientId = DocumentsDbInitializer.Pat0101Id },
        new() { EncounterId = DocumentsDbInitializer.Enc0102_1Id, TenantId = DocumentsDbInitializer.NorteTenantId, RecordId = DocumentsDbInitializer.Rec0102Id, PatientId = DocumentsDbInitializer.Pat0102Id },
        new() { EncounterId = DocumentsDbInitializer.Enc0104_1Id, TenantId = DocumentsDbInitializer.NorteTenantId, RecordId = DocumentsDbInitializer.Rec0104Id, PatientId = DocumentsDbInitializer.Pat0104Id },
        new() { EncounterId = DocumentsDbInitializer.Enc0101_InProgressId, TenantId = DocumentsDbInitializer.NorteTenantId, RecordId = DocumentsDbInitializer.Rec0101Id, PatientId = DocumentsDbInitializer.Pat0101Id },
    ];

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
        var opts = optionsAccessor.Value;
        if (opts.SimulateUnavailable)
        {
            return Task.FromResult(DocumentAccessResult.Unavailable());
        }

        if (operation == DocumentAccessOperation.UploadStudyPdf &&
            (actorRole != OrgRole.ESPECIALISTA || !opts.SpecialistsWithUploadPermission.Contains(actorAccountId)))
        {
            return Task.FromResult(DocumentAccessResult.Deny("FORBIDDEN_STUDY_UPLOAD", "La carga exige permiso efectivo de un especialista."));
        }

        var patients = opts.Patients.Count > 0 ? opts.Patients : DefaultPatients;
        var patient = patients.FirstOrDefault(p => p.TenantId == tenantId && p.PatientId == patientId);
        if (patient is null || (recordId is Guid rId && rId != Guid.Empty && patient.RecordId != rId))
        {
            return Task.FromResult(DocumentAccessResult.MissingPatient());
        }

        if (encounterId is Guid encId && encId != Guid.Empty)
        {
            var encounters = opts.Encounters.Count > 0 ? opts.Encounters : DefaultEncounters;
            var matchEnc = encounters.FirstOrDefault(e =>
                e.TenantId == tenantId &&
                e.EncounterId == encId &&
                e.PatientId == patient.PatientId &&
                e.RecordId == patient.RecordId);
            if (matchEnc is null)
            {
                return Task.FromResult(DocumentAccessResult.MissingEncounter());
            }
        }

        var linked = actorRole switch
        {
            OrgRole.ESPECIALISTA => patient.PrimarySpecialistId == actorAccountId || patient.TreatingSpecialistIds.Contains(actorAccountId),
            OrgRole.AUXILIAR => IsInOrdinaryScope(patient, ResolveAuxiliaryEntry(opts, tenantId, actorAccountId)?.LinkedSpecialistIds ?? []),
            _ => false
        };
        return Task.FromResult(linked
            ? DocumentAccessResult.Allow(patient.RecordId)
            : DocumentAccessResult.Deny("NO_CLINICAL_LINK", "La operación requiere un vínculo clínico vigente."));
    }
    public Task<DocumentScopeQueryResult> GetAuthorizedScopeAsync(
        Guid actorAccountId,
        Guid tenantId,
        OrgRole actorRole,
        CancellationToken cancellationToken = default)
    {
        var opts = optionsAccessor.Value;
        if (opts.SimulateUnavailable)
        {
            return Task.FromResult(DocumentScopeQueryResult.Unavailable());
        }

        var patients = (opts.Patients.Count > 0 ? opts.Patients : DefaultPatients)
            .Where(p => p.TenantId == tenantId)
            .ToList();

        if (actorRole == OrgRole.ESPECIALISTA)
        {
            var ids = patients
                .Where(p => p.PrimarySpecialistId == actorAccountId || p.TreatingSpecialistIds.Contains(actorAccountId))
                .Select(p => p.PatientId)
                .ToHashSet();
            return Task.FromResult(DocumentScopeQueryResult.ForLinkedActor(ids));
        }

        if (actorRole == OrgRole.AUXILIAR)
        {
            var auxEntry = ResolveAuxiliaryEntry(opts, tenantId, actorAccountId);
            var linkedSpecialists = auxEntry?.LinkedSpecialistIds ?? [];
            var ids = patients
                .Where(p => IsInOrdinaryScope(p, linkedSpecialists))
                .Select(p => p.PatientId)
                .ToHashSet();
            return Task.FromResult(DocumentScopeQueryResult.ForLinkedActor(ids));
        }

        return Task.FromResult(DocumentScopeQueryResult.Unavailable());
    }

    private static AuxiliaryDocumentLinkEntry? ResolveAuxiliaryEntry(
        AccessControlOptions options,
        Guid tenantId,
        Guid auxiliaryAccountId)
    {
        var links = options.AuxiliaryLinks.Count > 0 ? options.AuxiliaryLinks : DefaultAuxiliaryLinks;
        return links.FirstOrDefault(l =>
            l.TenantId == tenantId && l.AuxiliaryAccountId == auxiliaryAccountId);
    }

    private static bool IsInOrdinaryScope(
        PatientDocumentScopeEntry patient,
        IReadOnlyCollection<Guid> linkedSpecialists)
    {
        if (linkedSpecialists.Count == 0)
        {
            return false;
        }

        return (patient.PrimarySpecialistId is Guid primary && linkedSpecialists.Contains(primary)) ||
               patient.TreatingSpecialistIds.Any(linkedSpecialists.Contains);
    }
}
