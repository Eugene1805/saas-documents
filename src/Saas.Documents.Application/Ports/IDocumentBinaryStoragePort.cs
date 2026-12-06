namespace Saas.Documents.Application.Ports;

public interface IDocumentBinaryStoragePort
{
    Task<byte[]?> GetPdfBytesAsync(
        Guid tenantId,
        Guid documentId,
        CancellationToken cancellationToken = default);
}
