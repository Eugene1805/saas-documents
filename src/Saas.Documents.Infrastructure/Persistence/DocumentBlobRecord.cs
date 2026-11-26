namespace Saas.Documents.Infrastructure.Persistence;

public sealed class DocumentBlobRecord
{
    private DocumentBlobRecord() { }

    public DocumentBlobRecord(Guid documentId, Guid tenantId, byte[] content)
    {
        DocumentId = documentId;
        TenantId = tenantId;
        Content = content;
    }

    public Guid DocumentId { get; private set; }
    public Guid TenantId { get; private set; }
    public byte[] Content { get; private set; } = [];
}
