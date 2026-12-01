using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Saas.Documents.Application.Ports;
using Saas.Documents.Infrastructure.Persistence.Tenancy;
using Saas.Documents.Infrastructure.Security;
using Testcontainers.PostgreSql;
using SysDirectory = System.IO.Directory;

namespace Saas.Documents.IntegrationTests;

public sealed class TlsFirstBindingIntegrationTests
{
    private sealed class StaticOptionsMonitor(TenantDatabasesOptions currentValue)
        : IOptionsMonitor<TenantDatabasesOptions>
    {
        public TenantDatabasesOptions CurrentValue => currentValue;
        public TenantDatabasesOptions Get(string? name) => currentValue;
        public IDisposable? OnChange(Action<TenantDatabasesOptions, string?> listener) => null;
    }

    [Fact]
    public async Task PostgreSqlTlsVerifyFullAndAtomicTenantMetadataBinding_EnforcesTrustIsolationAndPartialState()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"vital-docs-pg-tls-{Guid.NewGuid():N}");
        SysDirectory.CreateDirectory(tempDir);

        try
        {
            var (caCert, caKey) = TlsTestPkiHelper.CreateCertificateAuthority("CN=Vital Documents Test PG CA");
            var (wrongCaCert, _) = TlsTestPkiHelper.CreateCertificateAuthority("CN=Vital Documents Wrong PG CA");
            using var _1 = caCert;
            using var _2 = caKey;
            using var _3 = wrongCaCert;

            var (pgCertPem, pgKeyPem) = TlsTestPkiHelper.CreateSignedServerCertificate(
                "localhost",
                caCert,
                caKey,
                ["localhost", "host.docker.internal"],
                [IPAddress.Loopback]);

            var goodCaPath = Path.Combine(tempDir, "ca.crt");
            var wrongCaPath = Path.Combine(tempDir, "wrong-ca.crt");
            TlsTestPkiHelper.WriteAsciiFile(goodCaPath, caCert.ExportCertificatePem());
            TlsTestPkiHelper.WriteAsciiFile(wrongCaPath, wrongCaCert.ExportCertificatePem());

            const string dbName = "documents";
            const string dbUser = "documents_owner";
            const string dbPass = "DocsTlsPass!1";

            await using var pgContainer = TlsTestPkiHelper.BuildTlsPostgresContainer(
                dbName,
                dbUser,
                dbPass,
                pgCertPem,
                pgKeyPem);
            await pgContainer.StartAsync();

            var host = pgContainer.Hostname;
            var port = pgContainer.GetMappedPublicPort(5432);
            var tenantA = Guid.Parse("10000000-0000-0000-0000-000000000101");
            var tenantB = Guid.Parse("10000000-0000-0000-0000-000000000202");

            var baseConnStr = $"Host={host};Port={port};Database={dbName};Username={dbUser};Password={dbPass};SslMode=Require;Timeout=5;Command Timeout=15";

            // 1. Wrong CA fails VerifyFull TLS handshake.
            var wrongMonitor = new StaticOptionsMonitor(new TenantDatabasesOptions
            {
                RequireVerifyFull = true,
                TrustDirectory = tempDir,
                CommonCaFileName = "wrong-ca.crt",
                Connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [tenantA.ToString("D")] = baseConnStr,
                },
            });
            var wrongResolver = new TenantConnectionResolver(wrongMonitor, new PostgreSqlTlsTrustResolver(wrongMonitor));
            Assert.True(wrongResolver.TryResolveConnectionString(tenantA, out var wrongVerifiedCs));
            await using (var wrongConn = new NpgsqlConnection(wrongVerifiedCs))
            {
                await Assert.ThrowsAsync<NpgsqlException>(() => wrongConn.OpenAsync());
            }

            // 2. Trusted CA passes VerifyFull + migrates atomically with documents.tenant_metadata.
            var goodOptions = new TenantDatabasesOptions
            {
                RequireVerifyFull = true,
                TrustDirectory = tempDir,
                CommonCaFileName = "ca.crt",
                PreparationLockTimeoutSeconds = 10,
                Connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [tenantA.ToString("D")] = baseConnStr,
                    [tenantB.ToString("D")] = baseConnStr,
                },
            };
            var goodMonitor = new StaticOptionsMonitor(goodOptions);
            var goodResolver = new TenantConnectionResolver(goodMonitor, new PostgreSqlTlsTrustResolver(goodMonitor));
            await using var pool = new TenantDataSourcePool(goodResolver);
            var factory = new NpgsqlTenantDocumentsDbContextFactory(pool);
            var migrator = new EfTenantDatabaseMigrator(
                pool,
                factory,
                Options.Create(goodOptions),
                new SystemClockAdapter());

            await migrator.EnsureMigratedAsync(tenantA);
            await migrator.VerifyBoundTenantAsync(tenantA);

            await using (var verifyDb = factory.CreateDbContext(tenantA))
            {
                Assert.False(verifyDb.Database.HasPendingModelChanges());
                var metadata = await verifyDb.TenantMetadata.SingleAsync();
                Assert.Equal(tenantA, metadata.TenantId);
            }

            // 3. Cross-tenant verification rejects with TENANT_IDENTITY_MISMATCH.
            var mismatchEx = await Assert.ThrowsAsync<TenantDatabaseUnavailableException>(
                () => migrator.VerifyBoundTenantAsync(tenantB));
            Assert.Equal("TENANT_IDENTITY_MISMATCH", mismatchEx.ErrorCode);

            var ensureMismatchEx = await Assert.ThrowsAsync<TenantDatabaseUnavailableException>(
                () => migrator.EnsureMigratedAsync(tenantB));
            Assert.Equal("TENANT_IDENTITY_MISMATCH", ensureMismatchEx.ErrorCode);

            // 4. Foreign schema/table rejected cleanly.
            await using var foreignPg = new PostgreSqlBuilder("postgres:17-alpine")
                .WithDatabase(dbName)
                .WithUsername(dbUser)
                .WithPassword(dbPass)
                .Build();
            await foreignPg.StartAsync();

            await using (var foreignConn = new NpgsqlConnection(foreignPg.GetConnectionString()))
            {
                await foreignConn.OpenAsync();
                await using var cmd = new NpgsqlCommand("CREATE TABLE public.stray_table (id int primary key);", foreignConn);
                await cmd.ExecuteNonQueryAsync();
            }

            var foreignOpts = new TenantDatabasesOptions
            {
                RequireVerifyFull = false,
                Connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [tenantA.ToString("D")] = foreignPg.GetConnectionString(),
                },
            };
            var foreignMon = new StaticOptionsMonitor(foreignOpts);
            await using var foreignPool = new TenantDataSourcePool(new TenantConnectionResolver(foreignMon));
            var foreignMigrator = new EfTenantDatabaseMigrator(
                foreignPool,
                new NpgsqlTenantDocumentsDbContextFactory(foreignPool),
                Options.Create(foreignOpts),
                new SystemClockAdapter());

            var foreignEx = await Assert.ThrowsAsync<TenantDatabaseUnavailableException>(
                () => foreignMigrator.EnsureMigratedAsync(tenantA));
            Assert.Equal("DOCUMENTS_UNKNOWN_DATABASE_SCHEMA", foreignEx.ErrorCode);

            // 5. Partial schema without documents.tenant_metadata rejected cleanly.
            await using var partialPg = new PostgreSqlBuilder("postgres:17-alpine")
                .WithDatabase(dbName)
                .WithUsername(dbUser)
                .WithPassword(dbPass)
                .Build();
            await partialPg.StartAsync();

            await using (var partialConn = new NpgsqlConnection(partialPg.GetConnectionString()))
            {
                await partialConn.OpenAsync();
                await using var cmd = new NpgsqlCommand(
                    "CREATE SCHEMA documents; CREATE TABLE documents.clinical_study_documents (id uuid primary key);",
                    partialConn);
                await cmd.ExecuteNonQueryAsync();
            }

            var partialOpts = new TenantDatabasesOptions
            {
                RequireVerifyFull = false,
                Connections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    [tenantA.ToString("D")] = partialPg.GetConnectionString(),
                },
            };
            var partialMon = new StaticOptionsMonitor(partialOpts);
            await using var partialPool = new TenantDataSourcePool(new TenantConnectionResolver(partialMon));
            var partialMigrator = new EfTenantDatabaseMigrator(
                partialPool,
                new NpgsqlTenantDocumentsDbContextFactory(partialPool),
                Options.Create(partialOpts),
                new SystemClockAdapter());

            var partialEx = await Assert.ThrowsAsync<TenantDatabaseUnavailableException>(
                () => partialMigrator.VerifyBoundTenantAsync(tenantA));
            Assert.Equal("DOCUMENTS_PARTIAL_PREPARATION_STATE", partialEx.ErrorCode);
        }
        finally
        {
            SysDirectory.Delete(tempDir, recursive: true);
        }
    }
}
