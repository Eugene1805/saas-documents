using Saas.Documents.Domain.ValueObjects;
using System.Net.Mime;
using Saas.Documents.Application.UseCases;
using Saas.Documents.Domain.Common;
using Saas.Documents.Domain.Policies;

namespace Saas.Documents.Api.Endpoints;

internal static class DocumentEndpoints
{
    public static void MapDocumentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/v1/documents")
            .WithTags("Documents")
            .RequireAuthorization();

        group.MapGet("/", async (
                HttpContext httpContext,
                ListStudyDocumentsUseCase useCase,
                Guid? recordId,
                Guid? patientId,
                Guid? encounterId,
                CancellationToken cancellationToken) =>
            {
                if (!httpContext.User.TryGetActorContext(out var actor))
                {
                    return Results.Unauthorized();
                }

                var result = await useCase.ExecuteAsync(actor, recordId, patientId, encounterId, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(result.Value)
                    : ProblemDetailsMapper.ToProblem(result.Error, httpContext);
            })
            .WithName("ListStudyDocuments")
            .WithSummary("Listar estudios PDF autorizados por rol y ámbito clínico (CU-04)")
            .Produces<StudyDocumentListResponse>(StatusCodes.Status200OK);

        group.MapGet("/{documentId:guid}", async (
                HttpContext httpContext,
                GetStudyDocumentByIdUseCase useCase,
                Guid documentId,
                CancellationToken cancellationToken) =>
            {
                if (!httpContext.User.TryGetActorContext(out var actor))
                {
                    return Results.Unauthorized();
                }

                var result = await useCase.ExecuteAsync(actor, documentId, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(result.Value)
                    : ProblemDetailsMapper.ToProblem(result.Error, httpContext);
            })
            .WithName("GetStudyDocumentById")
            .WithSummary("Consultar metadatos y bitácora de un estudio PDF (CU-04)")
            .WithDescription("Disponible para especialistas y auxiliares con vínculo clínico vigente.")
            .Produces<StudyDocumentDto>(StatusCodes.Status200OK);

        group.MapPost("/", async (
                HttpContext httpContext,
                UploadStudyDocumentUseCase useCase,
                CancellationToken cancellationToken) =>
            {
                if (!httpContext.User.TryGetActorContext(out var actor))
                {
                    return Results.Unauthorized();
                }

                if (actor.Role == OrgRole.AUXILIAR)
                {
                    return ProblemDetailsMapper.ToProblem(
                        new DomainError("FORBIDDEN_STUDY_UPLOAD", "La carga exige permiso efectivo de un especialista.", 403),
                        httpContext);
                }

                if (!httpContext.Request.HasFormContentType)
                {
                    return ProblemDetailsMapper.ToProblem(
                        new DomainError("INVALID_MULTIPART_REQUEST", "Se requiere multipart/form-data para cargar un estudio PDF.", 400),
                        httpContext);
                }

                IFormCollection form;
                try
                {
                    form = await httpContext.Request.ReadFormAsync(cancellationToken);
                }
                catch (InvalidDataException ex)
                {
                    return ProblemDetailsMapper.ToProblem(
                        new DomainError("INVALID_PDF_SIZE", ex.Message, 400),
                        httpContext);
                }

                if (!Guid.TryParse(form["patientId"].FirstOrDefault(), out var patientId) || patientId == Guid.Empty)
                {
                    return ProblemDetailsMapper.ToProblem(
                        new DomainError("INVALID_DOCUMENT_METADATA", "El campo patientId es obligatorio y debe ser un UUID válido.", 400),
                        httpContext);
                }

                Guid? recordId = null;
                var rawRecordId = form["recordId"].FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(rawRecordId))
                {
                    if (!Guid.TryParse(rawRecordId, out var parsedRecordId) || parsedRecordId == Guid.Empty)
                    {
                        return ProblemDetailsMapper.ToProblem(
                            new DomainError("INVALID_DOCUMENT_METADATA", "El campo recordId debe ser un UUID válido.", 400),
                            httpContext);
                    }

                    recordId = parsedRecordId;
                }

                Guid? encounterId = null;
                var rawEncounterId = form["encounterId"].FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(rawEncounterId))
                {
                    if (!Guid.TryParse(rawEncounterId, out var parsedEncounterId) || parsedEncounterId == Guid.Empty)
                    {
                        return ProblemDetailsMapper.ToProblem(
                            new DomainError("INVALID_DOCUMENT_METADATA", "El campo encounterId debe ser un UUID válido.", 400),
                            httpContext);
                    }

                    encounterId = parsedEncounterId;
                }

                var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
                if (file is null)
                {
                    return ProblemDetailsMapper.ToProblem(
                        new DomainError("MISSING_PDF_FILE", "Debes adjuntar el archivo PDF en el campo file.", 400),
                        httpContext);
                }

                if (file.Length > DocumentPolicy.MaxPdfSizeBytes)
                {
                    return ProblemDetailsMapper.ToProblem(
                        new DomainError("INVALID_PDF_SIZE", "El archivo PDF debe pesar entre 1 byte y 10 MB (CU-04 A1).", 400),
                        httpContext);
                }

                byte[] pdfBytes;
                await using (var stream = file.OpenReadStream())
                using (var ms = new MemoryStream((int)Math.Min(file.Length, DocumentPolicy.MaxPdfSizeBytes)))
                {
                    var buffer = new byte[81920];
                    var total = 0;
                    int read;
                    while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        total += read;
                        if (total > DocumentPolicy.MaxPdfSizeBytes)
                        {
                            return ProblemDetailsMapper.ToProblem(
                                new DomainError("INVALID_PDF_SIZE", "El archivo PDF debe pesar entre 1 byte y 10 MB (CU-04 A1).", 400),
                                httpContext);
                        }

                        ms.Write(buffer, 0, read);
                    }

                    pdfBytes = ms.ToArray();
                }

                var request = new UploadStudyDocumentRequest(
                    patientId,
                    recordId,
                    encounterId,
                    form["title"].FirstOrDefault(),
                    file.FileName,
                    file.ContentType,
                    form["previewNote"].FirstOrDefault(),
                    pdfBytes);

                var result = await useCase.ExecuteAsync(actor, request, cancellationToken);
                return result.IsSuccess
                    ? Results.Created($"/v1/documents/{result.Value.Id}", result.Value)
                    : ProblemDetailsMapper.ToProblem(result.Error, httpContext);
            })
            .DisableAntiforgery()
            .WithName("UploadStudyDocument")
            .WithDescription("Requiere un especialista con vínculo vigente y permiso CanUploadStudies.")
            .WithSummary("Cargar estudio diagnóstico PDF al expediente o atención autorizada (CU-04)")
            .Accepts<IFormFile>("multipart/form-data")
            .Produces<StudyDocumentDto>(StatusCodes.Status201Created);

        group.MapGet("/{documentId:guid}/content", async (
                HttpContext httpContext,
                DownloadStudyDocumentContentUseCase useCase,
                Guid documentId,
                CancellationToken cancellationToken) =>
            {
                if (!httpContext.User.TryGetActorContext(out var actor))
                {
                    return Results.Unauthorized();
                }

                var result = await useCase.ExecuteAsync(actor, documentId, cancellationToken);
                if (!result.IsSuccess)
                {
                    return ProblemDetailsMapper.ToProblem(result.Error, httpContext);
                }

                var file = result.Value;
                httpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
                httpContext.Response.Headers["Cache-Control"] = "private, no-store";
                httpContext.Response.Headers.ETag = $"\"{file.Sha256Hex}\"";
                var disposition = new ContentDisposition
                {
                    Inline = true,
                    FileName = file.FileName,
                };
                httpContext.Response.Headers.ContentDisposition = disposition.ToString();

                return Results.Bytes(file.Content, file.ContentType);
            })
            .WithName("DownloadStudyDocumentContent")
            .WithSummary("Recuperar contenido binario PDF del estudio autorizado (CU-04)")
            .Produces(StatusCodes.Status200OK, contentType: "application/pdf");
    }
}
