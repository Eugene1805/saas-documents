namespace Saas.Documents.Domain.ValueObjects;

public enum DocumentAccessOperation
{
    UploadStudyPdf,
    ReadStudyPdf,
    ListOwnUploadedStudies,
}

public enum AccessOutcome
{
    Allowed,
    Denied,
    MissingPatient,
    MissingEncounter,
    Unavailable,
}

public sealed record DocumentAccessResult(
    AccessOutcome Outcome,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    Guid? ResolvedRecordId = null)
{
    public static DocumentAccessResult Allow(Guid? resolvedRecordId = null) =>
        new(AccessOutcome.Allowed, ResolvedRecordId: resolvedRecordId);

    public static DocumentAccessResult Deny(string code, string message) =>
        new(AccessOutcome.Denied, code, message);

    public static DocumentAccessResult MissingPatient() =>
        new(AccessOutcome.MissingPatient, "PATIENT_NOT_FOUND", "El paciente o expediente no existe en esta clínica.");

    public static DocumentAccessResult MissingEncounter() =>
        new(AccessOutcome.MissingEncounter, "ENCOUNTER_NOT_FOUND", "La atención asociada no existe o no pertenece a este expediente y clínica.");

    public static DocumentAccessResult Unavailable() =>
        new(AccessOutcome.Unavailable, "ACCESS_CONTROL_UNAVAILABLE", "No es posible verificar permisos documentales en este momento.");
}

public sealed record DocumentScopeQueryResult(
    bool IsAvailable,
    bool OwnUploadedOnly,
    IReadOnlySet<Guid> AuthorizedPatientIds)
{
    public static DocumentScopeQueryResult Unavailable() =>
        new(false, false, new HashSet<Guid>());

    public static DocumentScopeQueryResult ForSpecialist(IReadOnlySet<Guid> patientIds) =>
        new(true, false, patientIds);

    public static DocumentScopeQueryResult ForAuxiliary(IReadOnlySet<Guid> patientIds) =>
        new(true, true, patientIds);
}
