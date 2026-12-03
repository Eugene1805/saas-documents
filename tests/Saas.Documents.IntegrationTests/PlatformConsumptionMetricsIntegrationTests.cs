using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Saas.Documents.Application.UseCases;
using Saas.Documents.Domain.Common;
using Saas.Documents.Infrastructure.Persistence.Tenancy;

namespace Saas.Documents.IntegrationTests;

public sealed class PlatformConsumptionMetricsIntegrationTests(MultiPostgresFixture fixture)
    : IClassFixture<MultiPostgresFixture>
{
    private sealed class ExtraTenantConnectionResolver(
        ITenantConnectionResolver inner,
        Guid extraTenantId) : ITenantConnectionResolver
    {
        public bool IncludeExtra { get; set; }

        public bool TryResolveConnectionString(Guid tenantId, out string connectionString) =>
            inner.TryResolveConnectionString(tenantId, out connectionString);

        public IReadOnlyCollection<Guid> ListConfiguredTenantIds()
        {
            var baseIds = inner.ListConfiguredTenantIds();
            return IncludeExtra ? [.. baseIds, extraTenantId] : baseIds;
        }
    }

    private static string MintJwt(Guid sub, string role, Guid? tenantId)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(MultiPostgresFixture.JwtPrivateKeyPem);
        var credentials = new SigningCredentials(
            new RsaSecurityKey(rsa.ExportParameters(true)),
            SecurityAlgorithms.RsaSha256);

        var now = DateTime.UtcNow;
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, sub.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new("role", role),
        };
        if (tenantId is Guid tid)
        {
            claims.Add(new Claim("tenant_id", tid.ToString()));
        }

        var token = new JwtSecurityToken(
            issuer: "saas-identity",
            audience: "vital-saas",
            claims: claims,
            notBefore: now.AddMinutes(-1),
            expires: now.AddMinutes(10),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static async Task UploadPdfAsync(
        HttpClient client,
        string token,
        Guid patientId,
        Guid recordId,
        int payloadSizeBytes)
    {
        var pdfBytes = new byte[Math.Max(16, payloadSizeBytes)];
        Array.Copy("%PDF-1.4\n"u8.ToArray(), pdfBytes, 9);

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(patientId.ToString()), "patientId");
        form.Add(new StringContent(recordId.ToString()), "recordId");
        form.Add(new StringContent("Estudio de prueba"), "title");
        var fileContent = new ByteArrayContent(pdfBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(fileContent, "file", "estudio.pdf");

        using var req = new HttpRequestMessage(HttpMethod.Post, "/v1/documents")
        {
            Content = form,
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
    }

    [Fact]
    public async Task PlatformConsumptionMetric_ReturnsByTenantBreakdownZeroPeriodCoverageAndOpenApi()
    {
        await using var factory = fixture.CreateFactory().WithWebHostBuilder(b =>
            b.UseSetting("OpenApi:Enabled", "true"));
        var client = factory.CreateDefaultClient();

        var superToken = MintJwt(MultiPostgresFixture.SuperAdminId, "SUPER_ADMIN", null);
        var adminAToken = MintJwt(MultiPostgresFixture.AdminAId, "ADMIN_CLINICA", MultiPostgresFixture.ClinicAId);
        var specAToken = MintJwt(MultiPostgresFixture.SpecAId, "ESPECIALISTA", MultiPostgresFixture.ClinicAId);
        var specBToken = MintJwt(MultiPostgresFixture.SpecBId, "ESPECIALISTA", MultiPostgresFixture.ClinicBId);

        // Upload 2500 bytes to ClinicA -> Ceil(2500 / 1024.0) = 3 KiB
        // Upload 100 bytes to ClinicB -> Ceil(100 / 1024.0) = 1 KiB
        await UploadPdfAsync(client, specAToken, MultiPostgresFixture.PatAId, MultiPostgresFixture.RecAId, 2500);
        await UploadPdfAsync(client, specBToken, MultiPostgresFixture.PatBId, MultiPostgresFixture.RecBId, 100);

        // 1. All time -> 2 docs, 4 KiB
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/v1/metrics/platform/consumption"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
            var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

            var payload = await resp.Content.ReadFromJsonAsync<PlatformDocumentConsumptionMetricResponse>();
            Assert.NotNull(payload);
            Assert.Equal("DOCUMENT_CONSUMPTION", payload.KpiKey);
            Assert.Equal("AVAILABLE", payload.Status);
            Assert.NotNull(payload.Data);
            Assert.Equal(2L, payload.Data.TotalDocuments);
            Assert.Equal(4L, payload.Data.TotalSizeKb);
            Assert.Equal(2, payload.Data.ByTenant.Count);

            var entryA = payload.Data.ByTenant.Single(t => t.TenantId == MultiPostgresFixture.ClinicAId);
            var entryB = payload.Data.ByTenant.Single(t => t.TenantId == MultiPostgresFixture.ClinicBId);
            Assert.Equal((1L, 3L), (entryA.TotalDocuments, entryA.TotalSizeKb));
            Assert.Equal((1L, 1L), (entryB.TotalDocuments, entryB.TotalSizeKb));
            Assert.Equal(2, payload.Coverage.CoveredTenantCount);
            Assert.Empty(payload.Coverage.UnavailableTenantIds);
        }

        // 2. Empty period -> 0 real for both tenants
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/v1/metrics/platform/consumption?fromDateGmt6=2025-01-01&toDateGmt6=2025-01-31"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
            var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

            var payload = await resp.Content.ReadFromJsonAsync<PlatformDocumentConsumptionMetricResponse>();
            Assert.NotNull(payload?.Data);
            Assert.Equal(0L, payload.Data.TotalDocuments);
            Assert.Equal(0L, payload.Data.TotalSizeKb);
            Assert.All(payload.Data.ByTenant, t => Assert.Equal((0L, 0L), (t.TotalDocuments, t.TotalSizeKb)));
        }

        // 3. Clinical role -> 403
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/v1/metrics/platform/consumption"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", adminAToken);
            var resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        }

        // 4. OpenAPI runtime schema verification (status, nullable data, coverage, int64 totalDocuments)
        var openApi = await client.GetStringAsync("/openapi/v1.json");
        using var openApiDoc = System.Text.Json.JsonDocument.Parse(openApi);
        var platformOp = openApiDoc.RootElement
            .GetProperty("paths")
            .GetProperty("/v1/metrics/platform/consumption")
            .GetProperty("get");
        var schemaRef = platformOp
            .GetProperty("responses")
            .GetProperty("200")
            .GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("schema")
            .GetProperty("$ref")
            .GetString()!;
        var envelopeSchemaName = schemaRef.Split('/').Last();
        var schemas = openApiDoc.RootElement.GetProperty("components").GetProperty("schemas");
        var envelopeProps = schemas.GetProperty(envelopeSchemaName).GetProperty("properties");

        Assert.True(envelopeProps.TryGetProperty("status", out _));
        Assert.True(envelopeProps.TryGetProperty("reason", out _));
        Assert.True(envelopeProps.TryGetProperty("coverage", out _));
        Assert.True(envelopeProps.TryGetProperty("data", out var dataProp));

        var dataAllowsNull =
            (dataProp.TryGetProperty("nullable", out var nul) && nul.GetBoolean()) ||
            (dataProp.TryGetProperty("type", out var tp) && tp.ValueKind == System.Text.Json.JsonValueKind.Array && tp.EnumerateArray().Any(e => e.GetString() == "null")) ||
            (dataProp.TryGetProperty("anyOf", out var anyOf) && anyOf.EnumerateArray().Any(e => e.TryGetProperty("type", out var t) && t.GetString() == "null")) ||
            (dataProp.TryGetProperty("oneOf", out var oneOf) && oneOf.EnumerateArray().Any(e => e.TryGetProperty("type", out var t) && t.GetString() == "null"));
        Assert.True(dataAllowsNull, $"Expected nullable data in OpenAPI schema, got: {dataProp}");

        var dataSchema = schemas.GetProperty("DocumentConsumptionDataDto").GetProperty("properties");
        Assert.Equal("int64", dataSchema.GetProperty("totalDocuments").GetProperty("format").GetString());
        var tenantSchema = schemas.GetProperty("TenantDocumentConsumptionDto").GetProperty("properties");
        Assert.Equal("int64", tenantSchema.GetProperty("totalDocuments").GetProperty("format").GetString());

        Assert.Contains("byTenant", openApi, StringComparison.Ordinal);
        Assert.Contains("coveredTenantIds", openApi, StringComparison.Ordinal);
        Assert.Contains("unavailableTenantIds", openApi, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PlatformConsumptionMetric_UnavailableTenantDatabase_ReturnsUnavailableWithExplicitCoverage()
    {
        ExtraTenantConnectionResolver? wrapper = null;

        await using var factory = fixture.CreateFactory().WithWebHostBuilder(b =>
            b.ConfigureServices(services =>
            {
                var descriptor = services.Single(d => d.ServiceType == typeof(ITenantConnectionResolver));
                services.Remove(descriptor);
                services.AddSingleton<ITenantConnectionResolver>(sp =>
                {
                    var inner = ActivatorUtilities.CreateInstance<TenantConnectionResolver>(sp);
                    wrapper = new ExtraTenantConnectionResolver(inner, MultiPostgresFixture.ClinicUnconfiguredId);
                    return wrapper;
                });
            }));

        var client = factory.CreateDefaultClient();
        Assert.NotNull(wrapper);
        wrapper.IncludeExtra = true;

        var superToken = MintJwt(MultiPostgresFixture.SuperAdminId, "SUPER_ADMIN", null);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/v1/metrics/platform/consumption");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
        var resp = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var payload = await resp.Content.ReadFromJsonAsync<PlatformDocumentConsumptionMetricResponse>();
        Assert.NotNull(payload);
        Assert.Equal("UNAVAILABLE", payload.Status);
        Assert.Null(payload.Data);
        Assert.Equal("ONE_OR_MORE_TENANT_DATABASES_UNAVAILABLE", payload.Reason);
        Assert.Equal(3, payload.Coverage.ConfiguredTenantCount);
        Assert.Equal(2, payload.Coverage.CoveredTenantCount);
        Assert.Contains(MultiPostgresFixture.ClinicUnconfiguredId, payload.Coverage.UnavailableTenantIds);
    }
}
