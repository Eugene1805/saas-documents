using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;

namespace Saas.Documents.IntegrationTests;

public sealed class MultiPostgresFixture : IAsyncLifetime
{
    public static readonly Guid ClinicAId = Guid.Parse("10000000-0000-0000-0000-0000000000a1");
    public static readonly Guid ClinicBId = Guid.Parse("10000000-0000-0000-0000-0000000000b2");
    public static readonly Guid ClinicUnconfiguredId = Guid.Parse("10000000-0000-0000-0000-0000000000c3");

    public static readonly Guid SuperAdminId = Guid.Parse("20000000-0000-0000-0000-000000000001");
    public static readonly Guid AdminAId = Guid.Parse("20000000-0000-0000-0000-000000000a01");
    public static readonly Guid SpecAId = Guid.Parse("20000000-0000-0000-0000-000000000a02");
    public static readonly Guid AuxAId = Guid.Parse("20000000-0000-0000-0000-000000000a03");
    public static readonly Guid SpecBId = Guid.Parse("20000000-0000-0000-0000-000000000b02");
    public static readonly Guid SpecUnconfiguredId = Guid.Parse("20000000-0000-0000-0000-000000000c02");

    public static readonly Guid PatAId = Guid.Parse("30000000-0000-0000-0000-000000000a01");
    public static readonly Guid PatBId = Guid.Parse("30000000-0000-0000-0000-000000000b01");
    public static readonly Guid PatCId = Guid.Parse("30000000-0000-0000-0000-000000000c01");

    public static readonly Guid RecAId = Guid.Parse("35000000-0000-0000-0000-000000000a01");
    public static readonly Guid RecBId = Guid.Parse("35000000-0000-0000-0000-000000000b01");
    public static readonly Guid RecCId = Guid.Parse("35000000-0000-0000-0000-000000000c01");

    public static readonly string JwtPrivateKeyPem;
    public static readonly string JwtPublicKeyPem;

    static MultiPostgresFixture()
    {
        using var rsa = RSA.Create(2048);
        JwtPrivateKeyPem = rsa.ExportPkcs8PrivateKeyPem();
        JwtPublicKeyPem = rsa.ExportSubjectPublicKeyInfoPem();
    }

    private readonly List<PostgreSqlContainer> _containers = [];

    public string TenantADbConnectionString { get; private set; } = string.Empty;
    public string TenantBDbConnectionString { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        var extA = Environment.GetEnvironmentVariable("TEST_TENANT_A_DB_CS");
        var extB = Environment.GetEnvironmentVariable("TEST_TENANT_B_DB_CS");

        if (!string.IsNullOrWhiteSpace(extA) && !string.IsNullOrWhiteSpace(extB))
        {
            TenantADbConnectionString = extA;
            TenantBDbConnectionString = extB;
            return;
        }

        var containerA = BuildPostgres("documents_alfa", "alfa_u", "alfa_p");
        var containerB = BuildPostgres("documents_beta", "beta_u", "beta_p");

        _containers.AddRange([containerA, containerB]);
        await Task.WhenAll(_containers.Select(c => c.StartAsync()));

        TenantADbConnectionString = containerA.GetConnectionString();
        TenantBDbConnectionString = containerB.GetConnectionString();
    }

    public WebApplicationFactory<Program> CreateFactory()
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");

            var settings = new Dictionary<string, string?>
            {
                [$"TenantDatabases:Connections:{ClinicAId}"] = TenantADbConnectionString,
                [$"TenantDatabases:Connections:{ClinicBId}"] = TenantBDbConnectionString,
                ["Jwt:Issuer"] = "saas-identity",
                ["Jwt:Audience"] = "vital-saas",
                ["Jwt:PublicKeyPem"] = JwtPublicKeyPem,
                ["Platform:Mode"] = "Local",
                ["AccessControl:Mode"] = "Local",
                ["SeedDemoData"] = "false",
                ["OpenApi:Enabled"] = "false",

                ["Platform:Tenants:0:TenantId"] = ClinicAId.ToString(),
                ["Platform:Tenants:0:State"] = "ACTIVA",
                ["Platform:Tenants:1:TenantId"] = ClinicBId.ToString(),
                ["Platform:Tenants:1:State"] = "ACTIVA",
                ["Platform:Tenants:2:TenantId"] = ClinicUnconfiguredId.ToString(),
                ["Platform:Tenants:2:State"] = "ACTIVA",

                ["AccessControl:Patients:0:PatientId"] = PatAId.ToString(),
                ["AccessControl:Patients:0:TenantId"] = ClinicAId.ToString(),
                ["AccessControl:Patients:0:RecordId"] = RecAId.ToString(),
                ["AccessControl:Patients:0:PrimarySpecialistId"] = SpecAId.ToString(),

                ["AccessControl:Patients:1:PatientId"] = PatBId.ToString(),
                ["AccessControl:Patients:1:TenantId"] = ClinicBId.ToString(),
                ["AccessControl:Patients:1:RecordId"] = RecBId.ToString(),
                ["AccessControl:Patients:1:PrimarySpecialistId"] = SpecBId.ToString(),

                ["AccessControl:Patients:2:PatientId"] = PatCId.ToString(),
                ["AccessControl:Patients:2:TenantId"] = ClinicUnconfiguredId.ToString(),
                ["AccessControl:Patients:2:RecordId"] = RecCId.ToString(),
                ["AccessControl:Patients:2:PrimarySpecialistId"] = SpecUnconfiguredId.ToString(),

                ["AccessControl:AuxiliaryLinks:0:AuxiliaryAccountId"] = AuxAId.ToString(),
                ["AccessControl:AuxiliaryLinks:0:TenantId"] = ClinicAId.ToString(),
                ["AccessControl:SpecialistsWithUploadPermission:0"] = SpecAId.ToString(),
                ["AccessControl:SpecialistsWithUploadPermission:1"] = SpecBId.ToString(),
                ["AccessControl:AuxiliaryLinks:0:LinkedSpecialistIds:0"] = SpecAId.ToString(),
            };

            foreach (var kv in settings)
            {
                builder.UseSetting(kv.Key, kv.Value);
            }
        });
    }

    public async Task DisposeAsync()
    {
        await Task.WhenAll(_containers.Select(c => c.DisposeAsync().AsTask()));
    }

    private static PostgreSqlContainer BuildPostgres(string database, string username, string password) =>
        new PostgreSqlBuilder("postgres:17-alpine")
            .WithDatabase(database)
            .WithUsername(username)
            .WithPassword(password)
            .Build();
}
