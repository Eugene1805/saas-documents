using System.Security.Cryptography;
using System.Text;
using Saas.Documents.Domain.Common;
using Saas.Documents.Domain.ValueObjects;

namespace Saas.Documents.Domain.Policies;

public sealed record ValidatedPdfPayload(
    string CleanTitle,
    string CleanFileName,
    int FileSizeKb,
    string Sha256Hex,
    string? CleanPreviewNote);

public static class DocumentPolicy
{
    public const int MaxPdfSizeBytes = 10 * 1024 * 1024;
    public const int MaxTitleLength = 200;
    public const int MaxPreviewNoteLength = 500;
    private static readonly byte[] PdfMagicHeader = [0x25, 0x50, 0x44, 0x46, 0x2D]; // %PDF-

    public static Result<Guid> RequireActiveClinicActor(
        DocumentActorContext actor,
        TenantAccessSnapshot? tenant)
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

        if (tenant is null)
        {
            return Result<Guid>.Failure(
                "TENANT_NOT_FOUND",
                "La clínica especificada no existe.",
                403);
        }

        if (tenant.State == TenantState.SUSPENDIDA)
        {
            return Result<Guid>.Failure(
                "TENANT_SUSPENDED",
                "La clínica se encuentra suspendida y no permite operar documentos clínicos.",
                403);
        }

        if (tenant.State != TenantState.ACTIVA || !tenant.MayAuthenticate)
        {
            return Result<Guid>.Failure(
                "TENANT_NOT_ACTIVE",
                "La clínica aún no está activa.",
                403);
        }

        return Result<Guid>.Success(actor.TenantId.Value);
    }

    public static Result RequirePlatformMetricsRole(DocumentActorContext actor)
    {
        if (actor.Role != OrgRole.SUPER_ADMIN || actor.TenantId is not null)
        {
            return Result.Failure(
                "FORBIDDEN_METRICS_ROLE",
                "El indicador global de consumo documental corresponde exclusivamente a SUPER_ADMIN (CU-16).",
                403);
        }

        return Result.Success();
    }

    public static Result<ValidatedPdfPayload> ValidatePdfUpload(
        string? title,
        string? fileName,
        string? contentType,
        string? previewNote,
        ReadOnlySpan<byte> pdfBytes)
    {
        var cleanTitle = title?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(cleanTitle) || cleanTitle.Length > MaxTitleLength)
        {
            return Result<ValidatedPdfPayload>.Failure(
                "INVALID_DOCUMENT_METADATA",
                $"El título del estudio es obligatorio y no debe exceder {MaxTitleLength} caracteres.",
                400);
        }

        var cleanNote = string.IsNullOrWhiteSpace(previewNote) ? null : previewNote.Trim();
        if (cleanNote is { Length: > MaxPreviewNoteLength })
        {
            return Result<ValidatedPdfPayload>.Failure(
                "INVALID_DOCUMENT_METADATA",
                $"La nota resumen no debe exceder {MaxPreviewNoteLength} caracteres.",
                400);
        }

        var rawBaseName = Path.GetFileName(fileName?.Trim() ?? string.Empty);
        var sanitizedFileName = SanitizeFileName(rawBaseName);
        if (!sanitizedFileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return Result<ValidatedPdfPayload>.Failure(
                "INVALID_PDF_FORMAT",
                "Solo se admiten archivos con extensión .pdf en el MVP (CU-04 A1).",
                400);
        }

        if (!string.IsNullOrWhiteSpace(contentType))
        {
            var normalizedMime = contentType.Split(';', 2)[0].Trim();
            if (!string.Equals(normalizedMime, "application/pdf", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(normalizedMime, "application/x-pdf", StringComparison.OrdinalIgnoreCase))
            {
                return Result<ValidatedPdfPayload>.Failure(
                    "INVALID_PDF_FORMAT",
                    "El tipo MIME debe corresponder a application/pdf (CU-04 A1).",
                    400);
            }
        }

        if (pdfBytes.Length == 0 || pdfBytes.Length > MaxPdfSizeBytes)
        {
            return Result<ValidatedPdfPayload>.Failure(
                "INVALID_PDF_SIZE",
                "El archivo PDF debe pesar entre 1 byte y 10 MB (CU-04 A1).",
                400);
        }

        if (!HasPdfMagicHeader(pdfBytes))
        {
            return Result<ValidatedPdfPayload>.Failure(
                "INVALID_PDF_FORMAT",
                "El contenido binario del archivo no corresponde a un documento PDF válido (%PDF-).",
                400);
        }

        var hashBytes = SHA256.HashData(pdfBytes);
        var sha256Hex = Convert.ToHexStringLower(hashBytes);
        var sizeKb = Math.Max(1, (int)Math.Ceiling(pdfBytes.Length / 1024d));

        return Result<ValidatedPdfPayload>.Success(
            new ValidatedPdfPayload(cleanTitle, sanitizedFileName, sizeKb, sha256Hex, cleanNote));
    }

    public static bool HasPdfMagicHeader(ReadOnlySpan<byte> bytes)
    {
        var start = 0;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            start = 3;
        }

        while (start < bytes.Length && (bytes[start] == ' ' || bytes[start] == '\t' || bytes[start] == '\r' || bytes[start] == '\n'))
        {
            start++;
        }

        return bytes.Length - start >= PdfMagicHeader.Length &&
               bytes.Slice(start, PdfMagicHeader.Length).SequenceEqual(PdfMagicHeader);
    }

    private static string SanitizeFileName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(rawName.Length);
        foreach (var ch in rawName)
        {
            if (char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' or ' ')
            {
                sb.Append(ch == ' ' ? '-' : ch);
            }
        }

        return sb.ToString().Trim('-');
    }
}
