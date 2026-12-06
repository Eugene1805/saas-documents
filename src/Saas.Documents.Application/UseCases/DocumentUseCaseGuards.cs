using Saas.Documents.Application.Ports;
using Saas.Documents.Domain.Common;
using Saas.Documents.Domain.Policies;
using Saas.Documents.Domain.ValueObjects;

namespace Saas.Documents.Application.UseCases;

internal static class DocumentUseCaseGuards
{
    public static async Task<Result<Guid>> ResolveActiveClinicActorAsync(
        DocumentActorContext actor,
        ITenantAccessStatePort tenantAccessState,
        CancellationToken cancellationToken)
    {
        if (actor.Role == OrgRole.SUPER_ADMIN || actor.Role == OrgRole.ADMIN_CLINICA)
        {
            return Result<Guid>.Failure(
                "FORBIDDEN_STUDY_ROLE",
                "SuperAdmin y AdminClinica no acceden ni cargan estudios clínicos de pacientes (CU-04 / CU-10).",
                403);
        }

        if (actor.TenantId is null || actor.TenantId == Guid.Empty)
        {
            return Result<Guid>.Failure(
                "INVALID_TENANT_CONTEXT",
                "El token clínico carece de identificador de clínica.",
                401);
        }

        var lookup = await tenantAccessState.GetTenantStateAsync(actor.TenantId.Value, cancellationToken);
        if (!lookup.IsAvailable)
        {
            return Result<Guid>.Failure(
                "PLATFORM_UNAVAILABLE",
                "No es posible verificar el estado de la clínica en este momento.",
                503);
        }

        return DocumentPolicy.RequireActiveClinicActor(actor, lookup.Tenant);
    }

    public static DomainError MapScopeError(DocumentScopeQueryResult scope) =>
        scope.IsDenied
            ? new("FORBIDDEN_DOCUMENT_ACCESS", "El actor no tiene acceso clínico vigente.", 403)
            : scope.IsLimitExceeded
                ? new("CLINICAL_SCOPE_LIMIT_EXCEEDED", "El ámbito documental supera el límite soportado.", 429)
                : new("ACCESS_CONTROL_UNAVAILABLE", "No es posible determinar el ámbito documental autorizado.", 503);

    public static DomainError MapAccessError(DocumentAccessResult access) =>
        access.Outcome switch
        {
            AccessOutcome.Unavailable => new DomainError(
                access.ErrorCode ?? "ACCESS_CONTROL_UNAVAILABLE",
                access.ErrorMessage ?? "No es posible verificar permisos documentales en este momento.",
                503),
            AccessOutcome.MissingPatient => new DomainError(
                access.ErrorCode ?? "PATIENT_NOT_FOUND",
                access.ErrorMessage ?? "Paciente o expediente no encontrado en esta clínica.",
                404),
            AccessOutcome.MissingEncounter => new DomainError(
                access.ErrorCode ?? "ENCOUNTER_NOT_FOUND",
                access.ErrorMessage ?? "Atención no encontrada dentro de este expediente y clínica.",
                404),
            _ => new DomainError(
                access.ErrorCode ?? "FORBIDDEN_DOCUMENT_ACCESS",
                access.ErrorMessage ?? "No cuentas con permiso para esta operación documental.",
                403),
        };
}
