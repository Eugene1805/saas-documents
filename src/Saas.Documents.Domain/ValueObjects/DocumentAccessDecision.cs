namespace Saas.Documents.Domain.ValueObjects;

public enum DocumentAccessOperation
{
    UploadStudyPdf,
    ReadStudyPdf,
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
    IReadOnlySet<Guid> AuthorizedPatientIds,
    bool IsDenied = false,
    bool IsLimitExceeded = false)
{
    public static DocumentScopeQueryResult Denied() => new(true, new HashSet<Guid>(), IsDenied: true);

    public static DocumentScopeQueryResult LimitExceeded() => new(true, new HashSet<Guid>(), IsLimitExceeded: true);

    public static DocumentScopeQueryResult Unavailable() =>
        new(false, new HashSet<Guid>());

    public static DocumentScopeQueryResult ForLinkedActor(IReadOnlySet<Guid> patientIds) => new(true, patientIds);
}
