using Saas.Documents.Application.Ports;
using Saas.Documents.Domain.Common;
using Saas.Documents.Domain.ValueObjects;

namespace Saas.Documents.Application.UseCases;

public sealed class GetStudyDocumentByIdUseCase(
    IDocumentRepository repository,
    ITenantAccessStatePort tenantAccessState,
    IDocumentAccessControlPort accessControl)
{
    public async Task<Result<StudyDocumentDto>> ExecuteAsync(
        DocumentActorContext actor,
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        var tenantCheck = await DocumentUseCaseGuards.ResolveActiveClinicActorAsync(
            actor,
            tenantAccessState,
            cancellationToken);
        if (!tenantCheck.IsSuccess)
        {
            return Result<StudyDocumentDto>.Failure(tenantCheck.Error);
        }

        var tenantId = tenantCheck.Value;
        var doc = await repository.GetByIdAsync(tenantId, documentId, cancellationToken);
        if (doc is null)
        {
            return Result<StudyDocumentDto>.Failure(
                "DOCUMENT_NOT_FOUND",
                "El estudio PDF solicitado no existe dentro de esta clínica.",
                404);
        }

        if (actor.Role == OrgRole.AUXILIAR)
        {
            if (doc.UploadedByAccountId != actor.AccountId)
            {
                return Result<StudyDocumentDto>.Failure(
                    "FORBIDDEN_DOCUMENT_READ",
                    "Un auxiliar solo puede consultar metadatos de estudios cargados por su propia cuenta (CU-04 A4).",
                    403);
            }

            var auxScope = await accessControl.EvaluateDocumentAccessAsync(
                actor.AccountId,
                tenantId,
                actor.Role,
                doc.PatientId,
                doc.RecordId,
                doc.EncounterId,
                DocumentAccessOperation.ListOwnUploadedStudies,
                cancellationToken);
            if (auxScope.Outcome != AccessOutcome.Allowed)
            {
                return Result<StudyDocumentDto>.Failure(DocumentUseCaseGuards.MapAccessError(auxScope));
            }

            return Result<StudyDocumentDto>.Success(StudyDocumentDto.FromDomain(doc, includeAuditLog: true));
        }

        var specialistAccess = await accessControl.EvaluateDocumentAccessAsync(
            actor.AccountId,
            tenantId,
            actor.Role,
            doc.PatientId,
            doc.RecordId,
            doc.EncounterId,
            DocumentAccessOperation.ReadStudyPdf,
            cancellationToken);
        if (specialistAccess.Outcome != AccessOutcome.Allowed)
        {
            return Result<StudyDocumentDto>.Failure(DocumentUseCaseGuards.MapAccessError(specialistAccess));
        }

        return Result<StudyDocumentDto>.Success(StudyDocumentDto.FromDomain(doc, includeAuditLog: true));
    }
}
