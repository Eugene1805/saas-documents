namespace Saas.Documents.Domain.ValueObjects;

public sealed record DocumentActorContext(
    Guid AccountId,
    Guid? TenantId,
    OrgRole Role,
    string FullName);
