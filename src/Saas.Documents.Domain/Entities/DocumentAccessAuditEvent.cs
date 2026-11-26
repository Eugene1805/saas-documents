using Saas.Documents.Domain.ValueObjects;

namespace Saas.Documents.Domain.Entities;

public sealed class DocumentAccessAuditEvent
{
    private DocumentAccessAuditEvent() { }

    internal DocumentAccessAuditEvent(
        Guid id,
        Guid documentId,
        Guid tenantId,
        string eventType,
        Guid actorAccountId,
        string actorName,
        OrgRole actorRole,
        DateTimeOffset occurredAtUtc)
    {
        Id = id;
        DocumentId = documentId;
        TenantId = tenantId;
        EventType = eventType;
        ActorAccountId = actorAccountId;
        ActorName = actorName;
        ActorRole = actorRole;
        OccurredAtUtc = occurredAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid DocumentId { get; private set; }
    public Guid TenantId { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public Guid ActorAccountId { get; private set; }
    public string ActorName { get; private set; } = string.Empty;
    public OrgRole ActorRole { get; private set; }
    public DateTimeOffset OccurredAtUtc { get; private set; }
}
