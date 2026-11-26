using Microsoft.Extensions.Options;
using Saas.Documents.Application.Ports;
using Saas.Documents.Domain.ValueObjects;
using Saas.Documents.Infrastructure.Persistence;

namespace Saas.Documents.Infrastructure.Platform;

public sealed class PlatformOptions
{
    public const string SectionName = "Platform";

    public string Mode { get; init; } = "Local";
    public bool SimulateUnavailable { get; init; }
    public List<TenantSeedEntry> Tenants { get; init; } = [];
}

public sealed class TenantSeedEntry
{
    public Guid TenantId { get; init; }
    public TenantState State { get; init; } = TenantState.ACTIVA;
}

internal sealed class LocalTenantAccessStateAdapter(
    IOptions<PlatformOptions> optionsAccessor) : ITenantAccessStatePort
{
    private static readonly IReadOnlyList<TenantSeedEntry> DefaultTenants =
    [
        new() { TenantId = DocumentsDbInitializer.NorteTenantId, State = TenantState.ACTIVA },
        new() { TenantId = DocumentsDbInitializer.ValleTenantId, State = TenantState.SUSPENDIDA },
        new() { TenantId = DocumentsDbInitializer.AuroraTenantId, State = TenantState.PENDIENTE_ADMIN },
        new() { TenantId = DocumentsDbInitializer.SurTenantId, State = TenantState.ACTIVA },
    ];

    public Task<TenantLookupResult> GetTenantStateAsync(
        Guid tenantId,
        CancellationToken cancellationToken = default)
    {
        var opts = optionsAccessor.Value;
        if (opts.SimulateUnavailable)
        {
            return Task.FromResult(TenantLookupResult.Unavailable());
        }

        var tenants = opts.Tenants.Count > 0 ? opts.Tenants : DefaultTenants;
        var match = tenants.FirstOrDefault(t => t.TenantId == tenantId);
        if (match is null)
        {
            return Task.FromResult(TenantLookupResult.NotFound());
        }

        return Task.FromResult(TenantLookupResult.Found(new TenantAccessSnapshot(match.TenantId, match.State)));
    }
}
