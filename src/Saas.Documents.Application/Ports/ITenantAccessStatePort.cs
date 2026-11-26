using Saas.Documents.Domain.ValueObjects;

namespace Saas.Documents.Application.Ports;

public sealed record TenantLookupResult(bool IsAvailable, TenantAccessSnapshot? Tenant)
{
    public static TenantLookupResult Unavailable() => new(false, null);
    public static TenantLookupResult NotFound() => new(true, null);
    public static TenantLookupResult Found(TenantAccessSnapshot tenant) => new(true, tenant);
}

public interface ITenantAccessStatePort
{
    Task<TenantLookupResult> GetTenantStateAsync(Guid tenantId, CancellationToken cancellationToken = default);
}
