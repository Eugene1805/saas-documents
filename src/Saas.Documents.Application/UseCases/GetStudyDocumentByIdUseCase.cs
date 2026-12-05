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
        var scope = await accessControl.GetAuthorizedScopeAsync(actor.AccountId, tenantId, actor.Role, cancellationToken);
        if (!scope.IsAvailable || scope.IsDenied || scope.IsLimitExceeded)
        {
            return Result<StudyDocumentDto>.Failure(DocumentUseCaseGuards.MapScopeError(scope));
        }

        var doc = await repository.GetByIdAsync(tenantId, documentId, cancellationToken, scope.AuthorizedPatientIds);
        if (doc is null)
        {
            return Result<StudyDocumentDto>.Failure(
                "DOCUMENT_NOT_FOUND",
                "El estudio PDF solicitado no existe dentro de esta clínica.",
                404);
        }

        var access = await accessControl.EvaluateDocumentAccessAsync(
            actor.AccountId,
            tenantId,
            actor.Role,
            doc.PatientId,
            doc.RecordId,
            doc.EncounterId,
            DocumentAccessOperation.ReadStudyPdf,
            cancellationToken);
        if (access.Outcome != AccessOutcome.Allowed)
        {
            return Result<StudyDocumentDto>.Failure(DocumentUseCaseGuards.MapAccessError(access));
        }

        return Result<StudyDocumentDto>.Success(StudyDocumentDto.FromDomain(doc, includeAuditLog: true));
    }
}
