using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Saas.Documents.Infrastructure.Persistence;

namespace Saas.Documents.IntegrationTests;

public sealed class MultiTenantIsolationIntegrationTests(MultiPostgresFixture fixture)
    : IClassFixture<MultiPostgresFixture>
{
    [Fact]
    public async Task StudiesAndPdfBlobs_ArePhysicallyIsolatedAcrossClinics_AndPlatformKpiAggregates()
    {
        await using var factory = fixture.CreateFactory();
        var client = factory.CreateDefaultClient();

        var auxAToken = SignJwt(MultiPostgresFixture.AuxAId, MultiPostgresFixture.ClinicAId, "AUXILIAR", "Aux Alfa", "aux@alfa.demo");
        var specAToken = SignJwt(MultiPostgresFixture.SpecAId, MultiPostgresFixture.ClinicAId, "ESPECIALISTA", "Dra. Alfa", "dra@alfa.demo");
        var adminAToken = SignJwt(MultiPostgresFixture.AdminAId, MultiPostgresFixture.ClinicAId, "ADMIN_CLINICA", "Admin Alfa", "admin@alfa.demo");
        var specBToken = SignJwt(MultiPostgresFixture.SpecBId, MultiPostgresFixture.ClinicBId, "ESPECIALISTA", "Dr. Beta", "dr@beta.demo");
        var superToken = SignJwt(MultiPostgresFixture.SuperAdminId, null, "SUPER_ADMIN", "Operador SaaS", "super@vital.demo");

        var samplePdf = DocumentsDbInitializer.BuildSampleStudyPdf();
        var expectedSha = Convert.ToHexStringLower(SHA256.HashData(samplePdf));

        Assert.Equal(HttpStatusCode.Forbidden, await GetStatusAsync(client, "/v1/documents", adminAToken));

        using var docAJson = await UploadPdfAsync(
            client,
            specAToken,
            MultiPostgresFixture.PatAId,
            MultiPostgresFixture.RecAId,
            "Radiografía Tórax Alfa",
            "torax-alfa.pdf",
            samplePdf);
        var docAId = docAJson.RootElement.GetProperty("id").GetString()!;
        Assert.Equal(expectedSha, docAJson.RootElement.GetProperty("sha256Hex").GetString());

        using (var auxListJson = await SendAndReadJsonAsync(client, HttpMethod.Get, "/v1/documents", auxAToken))
        {
            Assert.Equal(1, auxListJson.RootElement.GetProperty("total").GetInt32());
        }

        Assert.Equal(HttpStatusCode.OK, await GetStatusAsync(client, $"/v1/documents/{docAId}/content", auxAToken));

        // 3. Especialista de Alfa descarga el binario exacto y queda bitácora DOWNLOADED.
        using (var dlReq = new HttpRequestMessage(HttpMethod.Get, $"/v1/documents/{docAId}/content"))
        {
            dlReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", specAToken);
            var dlResp = await client.SendAsync(dlReq);
            Assert.Equal(HttpStatusCode.OK, dlResp.StatusCode);
            Assert.Equal("application/pdf", dlResp.Content.Headers.ContentType?.MediaType);
            var downloaded = await dlResp.Content.ReadAsByteArrayAsync();
            Assert.Equal(samplePdf, downloaded);
        }

        using (var detailJson = await SendAndReadJsonAsync(client, HttpMethod.Get, $"/v1/documents/{docAId}", specAToken))
        {
            Assert.True(detailJson.RootElement.GetProperty("auditLog").GetArrayLength() >= 2);
        }

        // 4. Clínica Beta opera en su propia BD PostgreSQL 17 y no ve el documento de Alfa (404).
        Assert.Equal(HttpStatusCode.NotFound, await GetStatusAsync(client, $"/v1/documents/{docAId}", specBToken));
        using var docBJson = await UploadPdfAsync(
            client,
            specBToken,
            MultiPostgresFixture.PatBId,
            MultiPostgresFixture.RecBId,
            "Eco Beta",
            "eco-beta.pdf",
            samplePdf);
        Assert.NotEqual(docAId, docBJson.RootElement.GetProperty("id").GetString());

        // 5. KPI SuperAdmin agrega ambas BDs configuradas sin PII (totalDocuments = 2).
        using (var kpiJson = await SendAndReadJsonAsync(client, HttpMethod.Get, "/v1/metrics/platform/consumption", superToken))
        {
            Assert.Equal("AVAILABLE", kpiJson.RootElement.GetProperty("status").GetString());
            Assert.Equal(2, kpiJson.RootElement.GetProperty("data").GetProperty("totalDocuments").GetInt32());
        }

        // 6. Conteos SQL directos por instancia PostgreSQL.
        Assert.Equal(1L, await CountSqlAsync(fixture.TenantADbConnectionString, "SELECT COUNT(*) FROM documents.clinical_study_documents;"));
        Assert.Equal(1L, await CountSqlAsync(fixture.TenantADbConnectionString, "SELECT COUNT(*) FROM documents.document_blobs;"));
        Assert.Equal(0L, await CountSqlAsync(fixture.TenantADbConnectionString, $"SELECT COUNT(*) FROM documents.clinical_study_documents WHERE tenant_id <> '{MultiPostgresFixture.ClinicAId}';"));

        Assert.Equal(1L, await CountSqlAsync(fixture.TenantBDbConnectionString, "SELECT COUNT(*) FROM documents.clinical_study_documents;"));
        Assert.Equal(1L, await CountSqlAsync(fixture.TenantBDbConnectionString, "SELECT COUNT(*) FROM documents.document_blobs;"));
        Assert.Equal(0L, await CountSqlAsync(fixture.TenantBDbConnectionString, $"SELECT COUNT(*) FROM documents.clinical_study_documents WHERE tenant_id <> '{MultiPostgresFixture.ClinicBId}';"));
    }

    [Fact]
    public async Task FailedBlobInsert_DoesNotLeaveDocumentMetadata()
    {
        await using var factory = fixture.CreateFactory();
        using var client = factory.CreateDefaultClient();
        var token = SignJwt(MultiPostgresFixture.SpecAId, MultiPostgresFixture.ClinicAId, "ESPECIALISTA", "Dra. Alfa", "dra@alfa.demo");
        var before = await CountSqlAsync(fixture.TenantADbConnectionString, "SELECT COUNT(*) FROM documents.clinical_study_documents;");
        await using var connection = new NpgsqlConnection(fixture.TenantADbConnectionString);
        await connection.OpenAsync();
        await using var reject = new NpgsqlCommand(
            "ALTER TABLE documents.document_blobs ADD CONSTRAINT synthetic_blob_failure CHECK (octet_length(content) > 10485760) NOT VALID;",
            connection);
        await reject.ExecuteNonQueryAsync();

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/documents");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(MultiPostgresFixture.PatAId.ToString("D")), "patientId");
            form.Add(new StringContent(MultiPostgresFixture.RecAId.ToString("D")), "recordId");
            form.Add(new StringContent("Prueba sintética"), "title");
            var pdf = new ByteArrayContent(DocumentsDbInitializer.BuildSampleStudyPdf());
            pdf.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
            form.Add(pdf, "file", "synthetic.pdf");
            request.Content = form;
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.Equal(before, await CountSqlAsync(fixture.TenantADbConnectionString, "SELECT COUNT(*) FROM documents.clinical_study_documents;"));
        }
        finally
        {
            await using var restore = new NpgsqlCommand(
                "ALTER TABLE documents.document_blobs DROP CONSTRAINT synthetic_blob_failure;", connection);
            await restore.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task UnconfiguredTenantDatabase_AndInvalidJwt_FailClosedCleanly()
    {
        await using var factory = fixture.CreateFactory();
        var client = factory.CreateDefaultClient();

        // 1. Tenant sin BD -> 503 fail-closed.
        var unconfToken = SignJwt(MultiPostgresFixture.SpecUnconfiguredId, MultiPostgresFixture.ClinicUnconfiguredId, "ESPECIALISTA", "Spec Sin BD", "spec@sinbd.demo");
        var resp503 = await client.SendAsync(new HttpRequestMessage(HttpMethod.Get, "/v1/documents")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", unconfToken) },
        });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, resp503.StatusCode);
        using var json503 = JsonDocument.Parse(await resp503.Content.ReadAsStringAsync());
        Assert.Equal("TENANT_DATABASE_NOT_CONFIGURED", json503.RootElement.GetProperty("code").GetString());

        // 2. Contrato IDENTITY-SEC-01 RS256 estricto -> 401 ante HS256, alg:none, otra clave, expirado o anomalías tenant_id.
        var valid = SignJwt(MultiPostgresFixture.SpecAId, MultiPostgresFixture.ClinicAId, "ESPECIALISTA", "Dra. Alfa", "dra@alfa.demo");
        Assert.Equal(HttpStatusCode.Unauthorized, await GetStatusAsync(client, "/v1/documents", SignHs256(MultiPostgresFixture.SpecAId, MultiPostgresFixture.ClinicAId, "ESPECIALISTA", MultiPostgresFixture.JwtPublicKeyPem)));

        var parts = valid.Split('.');
        var noneHeader = Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""");
        Assert.Equal(HttpStatusCode.Unauthorized, await GetStatusAsync(client, "/v1/documents", $"{noneHeader}.{parts[1]}."));

        using var otherRsa = RSA.Create(2048);
        Assert.Equal(HttpStatusCode.Unauthorized, await GetStatusAsync(client, "/v1/documents", SignJwt(MultiPostgresFixture.SpecAId, MultiPostgresFixture.ClinicAId, "ESPECIALISTA", "Dra. Alfa", "dra@alfa.demo", customPrivatePem: otherRsa.ExportPkcs8PrivateKeyPem())));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetStatusAsync(client, "/v1/documents", SignJwt(MultiPostgresFixture.SpecAId, MultiPostgresFixture.ClinicAId, "ESPECIALISTA", "Dra. Alfa", "dra@alfa.demo", issuedAtUtc: DateTime.UtcNow.AddMinutes(-20))));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetStatusAsync(client, "/v1/metrics/platform/consumption", SignJwt(MultiPostgresFixture.SuperAdminId, MultiPostgresFixture.ClinicAId, "SUPER_ADMIN", "Operador SaaS", "super@vital.demo")));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetStatusAsync(client, "/v1/documents", SignJwt(MultiPostgresFixture.SpecAId, null, "ESPECIALISTA", "Dra. Alfa", "dra@alfa.demo")));
    }

    private static string SignJwt(
        Guid accountId,
        Guid? tenantId,
        string role,
        string fullName,
        string email,
        string? customPrivatePem = null,
        DateTime? issuedAtUtc = null)
    {
        using var rsa = RSA.Create();
        rsa.ImportFromPem(customPrivatePem ?? MultiPostgresFixture.JwtPrivateKeyPem);
        var creds = new SigningCredentials(new RsaSecurityKey(rsa.ExportParameters(true)), SecurityAlgorithms.RsaSha256);
        var now = issuedAtUtc ?? DateTime.UtcNow;
        var claims = new List<Claim>
        {
            new("sub", accountId.ToString()),
            new("role", role),
            new("full_name", fullName),
            new("email", email),
        };
        if (tenantId is Guid tid)
        {
            claims.Add(new Claim("tenant_id", tid.ToString()));
        }

        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "saas-identity",
            audience: "vital-saas",
            claims: claims,
            notBefore: now.AddSeconds(-5),
            expires: now.AddMinutes(15),
            signingCredentials: creds));
    }

    private static string SignHs256(Guid accountId, Guid? tenantId, string role, string secret)
    {
        var creds = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)), SecurityAlgorithms.HmacSha256);
        var now = DateTime.UtcNow;
        var claims = new List<Claim> { new("sub", accountId.ToString()), new("role", role) };
        if (tenantId is Guid tid) claims.Add(new Claim("tenant_id", tid.ToString()));
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "saas-identity",
            audience: "vital-saas",
            claims: claims,
            notBefore: now.AddSeconds(-5),
            expires: now.AddMinutes(15),
            signingCredentials: creds));
    }

    private static async Task<JsonDocument> UploadPdfAsync(
        HttpClient client,
        string bearerToken,
        Guid patientId,
        Guid recordId,
        string title,
        string fileName,
        byte[] pdfBytes)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(patientId.ToString()), "patientId");
        form.Add(new StringContent(recordId.ToString()), "recordId");
        form.Add(new StringContent(title), "title");
        var fileContent = new ByteArrayContent(pdfBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(fileContent, "file", fileName);

        using var req = new HttpRequestMessage(HttpMethod.Post, "/v1/documents") { Content = form };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        var resp = await client.SendAsync(req);
        var raw = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.StatusCode == HttpStatusCode.Created, $"POST /v1/documents returned {(int)resp.StatusCode}: {raw}");
        return JsonDocument.Parse(raw);
    }

    private static async Task<JsonDocument> SendAndReadJsonAsync(HttpClient client, HttpMethod method, string url, string bearerToken)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        var resp = await client.SendAsync(req);
        var raw = await resp.Content.ReadAsStringAsync();
        Assert.True(resp.IsSuccessStatusCode, $"{method} {url} returned {(int)resp.StatusCode}: {raw}");
        return JsonDocument.Parse(raw);
    }

    private static async Task<HttpStatusCode> GetStatusAsync(HttpClient client, string url, string bearerToken)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        var resp = await client.SendAsync(req);
        return resp.StatusCode;
    }

    private static async Task<long> CountSqlAsync(string connectionString, string sql)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        var scalar = await cmd.ExecuteScalarAsync();
        return Convert.ToInt64(scalar);
    }
}
