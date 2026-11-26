using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Saas.Documents.Infrastructure.Persistence.Tenancy;

namespace Saas.Documents.UnitTests;

public sealed class TenantConnectionResolverTests
{
    private sealed class StaticOptionsMonitor(TenantDatabasesOptions value) : IOptionsMonitor<TenantDatabasesOptions>
    {
        public TenantDatabasesOptions CurrentValue { get; } = value;
        public TenantDatabasesOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<TenantDatabasesOptions, string?> listener) => null;
    }

    private sealed class NullChangeToken : IChangeToken
    {
        public bool HasChanged => false;
        public bool ActiveChangeCallbacks => false;
        public IDisposable RegisterChangeCallback(Action<object?> callback, object? state) => new Dummy();
        private sealed class Dummy : IDisposable { public void Dispose() { } }
    }

    [Fact]
    public void TryResolveConnectionString_SupportsConnectionsMap_AndCnpgSecretsDirectoryFormats()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"docs-cnpg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var tenantA = Guid.Parse("10000000-0000-0000-0000-0000000000a1");
            var tenantB = Guid.Parse("10000000-0000-0000-0000-0000000000b2");
            var tenantC = Guid.Parse("10000000-0000-0000-0000-0000000000c3");

            var dirA = Path.Combine(tempRoot, tenantA.ToString("D"));
            Directory.CreateDirectory(dirA);
            File.WriteAllText(Path.Combine(dirA, "uri"), "postgresql://user_a:pass_a@pg-a.cnpg.svc:5432/vital_documents_a?sslmode=require");

            var dirB = Path.Combine(tempRoot, tenantB.ToString("D"));
            Directory.CreateDirectory(dirB);
            File.WriteAllText(Path.Combine(dirB, "host"), "pg-b.cnpg.svc");
            File.WriteAllText(Path.Combine(dirB, "port"), "5432");
            File.WriteAllText(Path.Combine(dirB, "dbname"), "vital_documents_b");
            File.WriteAllText(Path.Combine(dirB, "username"), "user_b");
            File.WriteAllText(Path.Combine(dirB, "password"), "pass_b");

            var resolver = new TenantConnectionResolver(new StaticOptionsMonitor(new TenantDatabasesOptions
            {
                SecretsDirectory = tempRoot,
                Connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [tenantC.ToString("D")] = "Host=pg-c;Port=5432;Database=vital_documents_c;Username=u;Password=p",
                },
            }));

            Assert.True(resolver.TryResolveConnectionString(tenantA, out var csA));
            Assert.Contains("pg-a.cnpg.svc", csA);
            Assert.True(resolver.TryResolveConnectionString(tenantB, out var csB));
            Assert.Contains("vital_documents_b", csB);
            Assert.True(resolver.TryResolveConnectionString(tenantC, out var csC));
            Assert.Contains("vital_documents_c", csC);

            var all = resolver.ListConfiguredTenantIds();
            Assert.Contains(tenantA, all);
            Assert.Contains(tenantB, all);
            Assert.Contains(tenantC, all);
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }
}
