namespace Saas.Documents.Infrastructure.Persistence.Tenancy;

public sealed class TenantDatabasesOptions
{
    public const string SectionName = "TenantDatabases";

    public string? SecretsDirectory { get; init; }
    public Dictionary<string, string> Connections { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}
