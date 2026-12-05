namespace Saas.Documents.Domain.ValueObjects;

public enum TenantState
{
    PENDIENTE_ADMIN,
    ACTIVA,
    SUSPENDIDA,
}

public sealed record TenantAccessSnapshot(Guid TenantId, TenantState State, bool MayAuthenticate = true);
