namespace Saas.Documents.Application.Ports;

public interface IDocumentBinaryStoragePort
{
    Task SavePdfAsync(
        Guid tenantId,
        Guid documentId,
        ReadOnlyMemory<byte> pdfBytes,
        CancellationToken cancellationToken = default);

    Task<byte[]?> GetPdfBytesAsync(
        Guid tenantId,
        Guid documentId,
        CancellationToken cancellationToken = default);
}
