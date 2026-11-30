namespace Saas.Documents.Infrastructure.Persistence.Tenancy;

public sealed class TenantDatabasesOptions
{
    public const string SectionName = "TenantDatabases";
    public const string DefaultTrustDirectory = "/etc/saas/pki/postgresql";
    public const string DefaultCommonCaFileName = "ca.crt";
    public const string DefaultServiceDnsSuffix = "svc";
    public const string DefaultNamespace = "saas-tenant-databases";
    public const string DefaultDatabaseName = "documents";
    public const string DefaultUsername = "documents_owner";
    public const int DefaultAllowedPort = 5432;

    public string? SecretsDirectory { get; init; }

    public Dictionary<string, string> Connections { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public bool RequireVerifyFull { get; init; }

    public string TrustDirectory { get; init; } = DefaultTrustDirectory;

    public string CommonCaFileName { get; init; } = DefaultCommonCaFileName;

    public int PreparationLockTimeoutSeconds { get; init; } = 10;

    public bool EnforceDestinationPolicy { get; init; }

    public string ExpectedNamespace { get; init; } = DefaultNamespace;

    public string ServiceDnsSuffix { get; init; } = DefaultServiceDnsSuffix;

    public int AllowedPort { get; init; } = DefaultAllowedPort;

    public string ExpectedDatabaseName { get; init; } = DefaultDatabaseName;

    public string ExpectedUsername { get; init; } = DefaultUsername;

    public TenantLegacyTlsExceptionOptions LegacyLabException { get; init; } = new();
}

public sealed class TenantLegacyTlsExceptionOptions
{
    public const string DefaultLegacyCaFileName = "legacy-lab-ca.crt";

    public bool Enabled { get; init; }

    public Guid? TenantId { get; init; }

    public string ExpectedHost { get; init; } = string.Empty;

    public string CaFileName { get; init; } = DefaultLegacyCaFileName;

    public bool MatchesConnection(Guid tenantId, string host) =>
        Enabled
        && TenantId.HasValue
        && TenantId.Value != Guid.Empty
        && TenantId.Value == tenantId
        && !string.IsNullOrWhiteSpace(ExpectedHost)
        && !string.IsNullOrWhiteSpace(host)
        && string.Equals(ExpectedHost.Trim(), host.Trim(), StringComparison.OrdinalIgnoreCase);
}
