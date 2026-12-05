using Saas.Documents.Application.Ports;
using Saas.Documents.Domain.Common;
using Saas.Documents.Domain.Entities;
using Saas.Documents.Domain.Policies;
using Saas.Documents.Domain.ValueObjects;

namespace Saas.Documents.Application.UseCases;

public sealed class UploadStudyDocumentUseCase(
    IDocumentRepository repository,
    ITenantAccessStatePort tenantAccessState,
    IDocumentAccessControlPort accessControl,
    IClockPort clock)
{
    public async Task<Result<StudyDocumentDto>> ExecuteAsync(
        DocumentActorContext actor,
        UploadStudyDocumentRequest request,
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

        if (actor.Role != OrgRole.ESPECIALISTA)
        {
            return Result<StudyDocumentDto>.Failure(
                "FORBIDDEN_STUDY_UPLOAD", "Solo un especialista con permiso puede cargar estudios.", 403);
        }

        var tenantId = tenantCheck.Value;
        var access = await accessControl.EvaluateDocumentAccessAsync(
            actor.AccountId,
            tenantId,
            actor.Role,
            request.PatientId,
            request.RecordId,
            request.EncounterId,
            DocumentAccessOperation.UploadStudyPdf,
            cancellationToken);

        if (access.Outcome != AccessOutcome.Allowed || access.ResolvedRecordId is not Guid recordId)
        {
            return Result<StudyDocumentDto>.Failure(DocumentUseCaseGuards.MapAccessError(access));
        }

        var validated = DocumentPolicy.ValidatePdfUpload(
            request.Title,
            request.FileName,
            request.ContentType,
            request.PreviewNote,
            request.PdfBytes.Span);
        if (!validated.IsSuccess)
        {
            return Result<StudyDocumentDto>.Failure(validated.Error);
        }

        var payload = validated.Value;
        var documentId = Guid.NewGuid();
        var document = ClinicalStudyDocument.Create(
            documentId,
            tenantId,
            recordId,
            request.PatientId,
            request.EncounterId,
            payload.CleanTitle,
            payload.CleanFileName,
            request.PdfBytes.Length,
            payload.FileSizeKb,
            payload.Sha256Hex,
            payload.CleanPreviewNote,
            actor,
            clock.UtcNow);

        await repository.AddWithPdfAsync(document, request.PdfBytes, cancellationToken);

        return Result<StudyDocumentDto>.Success(StudyDocumentDto.FromDomain(document, includeAuditLog: true));
    }
}
