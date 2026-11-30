using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Saas.Documents.Infrastructure.Persistence;
using Saas.Documents.Infrastructure.Persistence.Tenancy;
using SysDirectory = System.IO.Directory;

namespace Saas.Documents.UnitTests;

public sealed class TlsSecurityTests
{
    private sealed class StaticOptionsMonitor(TenantDatabasesOptions currentValue)
        : IOptionsMonitor<TenantDatabasesOptions>
    {
        public TenantDatabasesOptions CurrentValue => currentValue;
        public TenantDatabasesOptions Get(string? name) => currentValue;
        public IDisposable? OnChange(Action<TenantDatabasesOptions, string?> listener) => null;
    }

    [Fact]
    public void DocumentsDbContext_HasNoPendingModelChanges()
    {
        var options = new DbContextOptionsBuilder<DocumentsDbContext>()
            .UseNpgsql("Host=localhost;Port=5432;Database=documents;Username=documents_owner;Password=dummy")
            .Options;

        using var dbContext = new DocumentsDbContext(options);
        Assert.False(dbContext.Database.HasPendingModelChanges());
    }

    [Fact]
    public void RequireVerifyFull_EnforcesCommonCaAndRejectsDowngradesAndPathTraversal()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"vital-docs-trust-{Guid.NewGuid():N}");
        SysDirectory.CreateDirectory(tempRoot);

        try
        {
            var caPath = Path.Combine(tempRoot, "ca.crt");
            var legacyCaPath = Path.Combine(tempRoot, "legacy-lab-ca.crt");
            CreateDummyCaFile(caPath, "CN=Vital Test PG CA");
            CreateDummyCaFile(legacyCaPath, "CN=Vital Legacy PG CA");

            var tenantA = Guid.Parse("10000000-0000-0000-0000-000000000011");
            var tenantB = Guid.Parse("10000000-0000-0000-0000-000000000022");

            var validResolver = CreateResolver(new TenantDatabasesOptions
            {
                RequireVerifyFull = true,
                TrustDirectory = tempRoot,
                CommonCaFileName = "ca.crt",
                Connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [tenantA.ToString("D")] = $"Host=pg-{tenantA:N}-rw.saas-tenant-databases.svc;Port=5432;Database=documents;Username=documents_owner;Password=p;SslMode=Require",
                    [tenantB.ToString("D")] = $"Host=pg-{tenantB:N}-rw.saas-tenant-databases.svc;Port=5432;Database=documents;Username=documents_owner;Password=p;SslMode=Disable",
                },
            });

            Assert.True(validResolver.TryResolveConnectionString(tenantA, out var resolvedA));
            Assert.Contains("SSL Mode=VerifyFull", resolvedA, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(caPath, resolvedA, StringComparison.Ordinal);

            Assert.False(validResolver.TryResolveConnectionString(tenantB, out _));

            var embeddedRootResolver = CreateResolver(new TenantDatabasesOptions
            {
                RequireVerifyFull = true,
                TrustDirectory = tempRoot,
                CommonCaFileName = "ca.crt",
                Connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [tenantA.ToString("D")] = $"Host=pg-{tenantA:N}-rw.saas-tenant-databases.svc;Port=5432;Database=documents;Username=documents_owner;Password=p;SslMode=Require;Root Certificate={caPath}",
                    [tenantB.ToString("D")] = $"Host=pg-{tenantB:N}-rw.saas-tenant-databases.svc;Port=5432;Database=documents;Username=documents_owner;Password=p;SslMode=Require;Trust Server Certificate=true",
                },
            });

            Assert.False(embeddedRootResolver.TryResolveConnectionString(tenantA, out _));
            Assert.False(embeddedRootResolver.TryResolveConnectionString(tenantB, out _));

            var traversalResolver = CreateResolver(new TenantDatabasesOptions
            {
                RequireVerifyFull = true,
                TrustDirectory = tempRoot,
                CommonCaFileName = "../ca.crt",
                Connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [tenantA.ToString("D")] = $"Host=pg-{tenantA:N}-rw.saas-tenant-databases.svc;Port=5432;Database=documents;Username=documents_owner;Password=p;SslMode=Require",
                },
            });
            Assert.False(traversalResolver.TryResolveConnectionString(tenantA, out _));

            var legacyResolver = CreateResolver(new TenantDatabasesOptions
            {
                RequireVerifyFull = true,
                EnforceDestinationPolicy = true,
                TrustDirectory = tempRoot,
                CommonCaFileName = "ca.crt",
                ExpectedDatabaseName = "documents",
                ExpectedUsername = "documents_owner",
                LegacyLabException = new TenantLegacyTlsExceptionOptions
                {
                    Enabled = true,
                    TenantId = tenantA,
                    ExpectedHost = "legacy-lab.internal",
                    CaFileName = "legacy-lab-ca.crt",
                },
                Connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [tenantA.ToString("D")] = "Host=legacy-lab.internal;Port=5432;Database=documents;Username=documents_owner;Password=p;SslMode=Require",
                    [tenantB.ToString("D")] = "Host=legacy-lab.internal;Port=5432;Database=documents;Username=documents_owner;Password=p;SslMode=Require",
                },
            });

            Assert.True(legacyResolver.TryResolveConnectionString(tenantA, out var legacyCs));
            Assert.Contains(legacyCaPath, legacyCs, StringComparison.Ordinal);
            Assert.False(legacyResolver.TryResolveConnectionString(tenantB, out _));
        }
        finally
        {
            SysDirectory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void EnforceDestinationPolicy_ValidatesHostPortDatabaseAndOwner()
    {
        var tenantId = Guid.Parse("10000000-0000-0000-0000-000000000077");
        var expectedHost = $"pg-{tenantId:N}-rw.saas-tenant-databases.svc";

        var resolver = CreateResolver(new TenantDatabasesOptions
        {
            RequireVerifyFull = false,
            EnforceDestinationPolicy = true,
            ExpectedNamespace = "saas-tenant-databases",
            ServiceDnsSuffix = "svc",
            AllowedPort = 5432,
            ExpectedDatabaseName = "documents",
            ExpectedUsername = "documents_owner",
            Connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [tenantId.ToString("D")] = $"Host={expectedHost};Port=5432;Database=documents;Username=documents_owner;Password=p",
            },
        });

        Assert.True(resolver.TryResolveConnectionString(tenantId, out _));

        var wrongOwner = CreateResolver(new TenantDatabasesOptions
        {
            EnforceDestinationPolicy = true,
            Connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [tenantId.ToString("D")] = $"Host={expectedHost};Port=5432;Database=documents;Username=billing_owner;Password=p",
            },
        });
        Assert.False(wrongOwner.TryResolveConnectionString(tenantId, out _));

        var wrongDb = CreateResolver(new TenantDatabasesOptions
        {
            EnforceDestinationPolicy = true,
            Connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [tenantId.ToString("D")] = $"Host={expectedHost};Port=5432;Database=identity;Username=documents_owner;Password=p",
            },
        });
        Assert.False(wrongDb.TryResolveConnectionString(tenantId, out _));

        var wrongPort = CreateResolver(new TenantDatabasesOptions
        {
            EnforceDestinationPolicy = true,
            Connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [tenantId.ToString("D")] = $"Host={expectedHost};Port=5433;Database=documents;Username=documents_owner;Password=p",
            },
        });
        Assert.False(wrongPort.TryResolveConnectionString(tenantId, out _));
    }

    private static TenantConnectionResolver CreateResolver(TenantDatabasesOptions options)
    {
        var monitor = new StaticOptionsMonitor(options);
        return new TenantConnectionResolver(monitor, new PostgreSqlTlsTrustResolver(monitor));
    }

    private static void CreateDummyCaFile(string path, string subject)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        var now = DateTimeOffset.UtcNow;
        using var cert = req.CreateSelfSigned(now.AddMinutes(-5), now.AddDays(5));
        File.WriteAllText(path, cert.ExportCertificatePem());
    }
}
