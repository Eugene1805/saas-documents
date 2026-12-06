using Saas.Documents.Application.Ports;
using Saas.Documents.Domain.Common;

namespace Saas.Documents.Application.UseCases;

public sealed class ListStudyDocumentsUseCase(
    IDocumentRepository repository,
    ITenantAccessStatePort tenantAccessState,
    IDocumentAccessControlPort accessControl)
{
    public async Task<Result<StudyDocumentListResponse>> ExecuteAsync(
        Domain.ValueObjects.DocumentActorContext actor,
        Guid? recordId,
        Guid? patientId,
        Guid? encounterId,
        CancellationToken cancellationToken = default)
    {
        var tenantCheck = await DocumentUseCaseGuards.ResolveActiveClinicActorAsync(
            actor,
            tenantAccessState,
            cancellationToken);
        if (!tenantCheck.IsSuccess)
        {
            return Result<StudyDocumentListResponse>.Failure(tenantCheck.Error);
        }

        var tenantId = tenantCheck.Value;
        var scope = await accessControl.GetAuthorizedScopeAsync(
            actor.AccountId,
            tenantId,
            actor.Role,
            cancellationToken);
        if (!scope.IsAvailable)
        {
            return Result<StudyDocumentListResponse>.Failure(
                "ACCESS_CONTROL_UNAVAILABLE",
                "No es posible determinar el ámbito documental autorizado en este momento.",
                503);
        }

        if (scope.IsDenied || scope.IsLimitExceeded)
        {
            var error = DocumentUseCaseGuards.MapScopeError(scope);
            return Result<StudyDocumentListResponse>.Failure(error);
        }
        var docs = await repository.ListAsync(
            tenantId,
            scope.AuthorizedPatientIds,
            null,
            recordId,
            patientId,
            encounterId,
            cancellationToken);

        var dtos = docs.Select(d => StudyDocumentDto.FromDomain(d)).ToList();
        return Result<StudyDocumentListResponse>.Success(new StudyDocumentListResponse(dtos.Count, dtos));
    }
}
