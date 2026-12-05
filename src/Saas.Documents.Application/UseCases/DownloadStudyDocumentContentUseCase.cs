using Saas.Documents.Application.Ports;
using Saas.Documents.Domain.Common;
using Saas.Documents.Domain.ValueObjects;

namespace Saas.Documents.Application.UseCases;

public sealed class DownloadStudyDocumentContentUseCase(
    IDocumentRepository repository,
    IDocumentBinaryStoragePort binaryStorage,
    ITenantAccessStatePort tenantAccessState,
    IDocumentAccessControlPort accessControl,
    IClockPort clock)
{
    public async Task<Result<DownloadedStudyFile>> ExecuteAsync(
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
            return Result<DownloadedStudyFile>.Failure(tenantCheck.Error);
        }

        var tenantId = tenantCheck.Value;
        var scope = await accessControl.GetAuthorizedScopeAsync(actor.AccountId, tenantId, actor.Role, cancellationToken);
        if (!scope.IsAvailable || scope.IsDenied || scope.IsLimitExceeded)
        {
            return Result<DownloadedStudyFile>.Failure(DocumentUseCaseGuards.MapScopeError(scope));
        }

        var doc = await repository.GetByIdAsync(tenantId, documentId, cancellationToken, scope.AuthorizedPatientIds);
        if (doc is null)
        {
            return Result<DownloadedStudyFile>.Failure(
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
            return Result<DownloadedStudyFile>.Failure(DocumentUseCaseGuards.MapAccessError(access));
        }

        var bytes = await binaryStorage.GetPdfBytesAsync(tenantId, documentId, cancellationToken);
        if (bytes is null || bytes.Length == 0)
        {
            return Result<DownloadedStudyFile>.Failure(
                "DOCUMENT_BLOB_MISSING",
                "El archivo binario PDF asociado no está disponible.",
                404);
        }

        var auditEvent = doc.RecordDownloadAudit(actor, clock.UtcNow);
        await repository.RecordAuditEventAsync(auditEvent, cancellationToken);

        return Result<DownloadedStudyFile>.Success(new DownloadedStudyFile(
            doc.Id,
            doc.FileName,
            doc.ContentType,
            doc.Sha256Hex,
            bytes));
    }
}
