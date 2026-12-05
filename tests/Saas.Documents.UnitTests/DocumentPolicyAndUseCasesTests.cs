using System.Text;
using Saas.Documents.Application.UseCases;
using Saas.Documents.Domain.Policies;
using Saas.Documents.Domain.ValueObjects;
using Saas.Documents.Infrastructure.Persistence;

namespace Saas.Documents.UnitTests;

public sealed class DocumentPolicyAndUseCasesTests
{
    private static readonly byte[] ValidPdfBytes = DocumentsDbInitializer.BuildSampleStudyPdf();

    private static readonly DocumentActorContext AdminNorte = new(
        DocumentsDbInitializer.AdminNorteAccountId,
        DocumentsDbInitializer.NorteTenantId,
        OrgRole.ADMIN_CLINICA,
        "Lic. Mariana Paredes");

    private static readonly DocumentActorContext SuperAdmin = new(
        DocumentsDbInitializer.SuperAdminAccountId,
        null,
        OrgRole.SUPER_ADMIN,
        "Operador Plataforma SaaS");

    private static readonly DocumentActorContext Mendoza = new(
        DocumentsDbInitializer.MendozaNorteAccountId,
        DocumentsDbInitializer.NorteTenantId,
        OrgRole.ESPECIALISTA,
        "Dra. Sofía Mendoza");

    private static readonly DocumentActorContext AuxRamirez = new(
        DocumentsDbInitializer.AuxRamirezNorteAccountId,
        DocumentsDbInitializer.NorteTenantId,
        OrgRole.AUXILIAR,
        "Enf. Clara Ramírez");

    private static readonly DocumentActorContext OtherAux = new(
        Guid.Parse("20000000-0000-0000-0000-000000000099"),
        DocumentsDbInitializer.NorteTenantId,
        OrgRole.AUXILIAR,
        "Aux. Segundo");

    [Fact]
    public void ValidatePdfUpload_RejectsNonPdfExtensionMimeSpoof_Oversized_AndInvalidMagicHeader()
    {
        var badExt = DocumentPolicy.ValidatePdfUpload("Placa", "foto.jpg", "image/jpeg", null, ValidPdfBytes);
        Assert.False(badExt.IsSuccess);
        Assert.Equal("INVALID_PDF_FORMAT", badExt.Error.Code);

        var badMagic = DocumentPolicy.ValidatePdfUpload("Falso", "estudio.pdf", "application/pdf", null, Encoding.ASCII.GetBytes("MZ_NOT_PDF"));
        Assert.False(badMagic.IsSuccess);
        Assert.Equal("INVALID_PDF_FORMAT", badMagic.Error.Code);

        var oversized = new byte[DocumentPolicy.MaxPdfSizeBytes + 1];
        ValidPdfBytes.CopyTo(oversized, 0);
        var tooBig = DocumentPolicy.ValidatePdfUpload("Pesado", "big.pdf", "application/pdf", null, oversized);
        Assert.False(tooBig.IsSuccess);
        Assert.Equal("INVALID_PDF_SIZE", tooBig.Error.Code);

        var ok = DocumentPolicy.ValidatePdfUpload("  ECG Control  ", "../ecg final.pdf", "application/pdf", "  Nota ", ValidPdfBytes);
        Assert.True(ok.IsSuccess);
        Assert.Equal("ecg-final.pdf", ok.Value.CleanFileName);
        Assert.Equal(64, ok.Value.Sha256Hex.Length);
    }

    [Fact]
    public async Task UploadListAndDownload_EnforcesCu04AndCu10RoleBoundaries()
    {
        var store = new InMemoryDocumentStore();
        var tenantPort = new StubTenantAccessStatePort();
        var aclPort = new StubDocumentAccessControlPort();
        var clock = new FakeClock(DateTimeOffset.Parse("2026-11-25T15:00:00-06:00"));

        var upload = new UploadStudyDocumentUseCase(store, tenantPort, aclPort, clock);
        var list = new ListStudyDocumentsUseCase(store, tenantPort, aclPort);
        var getById = new GetStudyDocumentByIdUseCase(store, tenantPort, aclPort);
        var download = new DownloadStudyDocumentContentUseCase(store, store, tenantPort, aclPort, clock);

        // AdminClinica y SuperAdmin no pueden subir ni listar estudios clínicos.
        var adminUpload = await upload.ExecuteAsync(AdminNorte, new UploadStudyDocumentRequest(
            DocumentsDbInitializer.Pat0101Id, DocumentsDbInitializer.Rec0101Id, null, "Lab", "lab.pdf", "application/pdf", null, ValidPdfBytes));
        Assert.Equal(403, adminUpload.Error.HttpStatus);
        Assert.Equal("FORBIDDEN_STUDY_ROLE", adminUpload.Error.Code);

        var superList = await list.ExecuteAsync(SuperAdmin, null, null, null);
        Assert.Equal("FORBIDDEN_STUDY_ROLE", superList.Error.Code);

        var auxUpload = await upload.ExecuteAsync(AuxRamirez, new UploadStudyDocumentRequest(
            DocumentsDbInitializer.Pat0101Id, DocumentsDbInitializer.Rec0101Id, DocumentsDbInitializer.Enc0101_1Id, "Biometría", "biometria.pdf", "application/pdf", "Recepción", ValidPdfBytes));
        Assert.Equal("FORBIDDEN_STUDY_UPLOAD", auxUpload.Error.Code);

        aclPort.SpecialistCanUpload = false;
        var deniedSpecialist = await upload.ExecuteAsync(Mendoza, new UploadStudyDocumentRequest(
            DocumentsDbInitializer.Pat0101Id, DocumentsDbInitializer.Rec0101Id, null, "Eco", "eco.pdf", "application/pdf", null, ValidPdfBytes));
        Assert.Equal("FORBIDDEN_STUDY_UPLOAD", deniedSpecialist.Error.Code);
        aclPort.SpecialistCanUpload = true;

        var specUpload = await upload.ExecuteAsync(Mendoza, new UploadStudyDocumentRequest(
            DocumentsDbInitializer.Pat0101Id, DocumentsDbInitializer.Rec0101Id, null, "Eco", "eco.pdf", "application/pdf", null, ValidPdfBytes));
        Assert.True(specUpload.IsSuccess);

        var specList = await list.ExecuteAsync(Mendoza, DocumentsDbInitializer.Rec0101Id, null, null);
        Assert.Equal(1, specList.Value.Total);

        var auxList = await list.ExecuteAsync(AuxRamirez, DocumentsDbInitializer.Rec0101Id, null, null);
        Assert.Equal(1, auxList.Value.Total);
        Assert.Equal(specUpload.Value.Id, auxList.Value.Items[0].Id);

        var otherAuxList = await list.ExecuteAsync(OtherAux, DocumentsDbInitializer.Rec0101Id, null, null);
        Assert.Equal(0, otherAuxList.Value.Total);

        var auxReadOther = await getById.ExecuteAsync(AuxRamirez, specUpload.Value.Id);
        Assert.True(auxReadOther.IsSuccess);

        var auxDownload = await download.ExecuteAsync(AuxRamirez, specUpload.Value.Id);
        Assert.True(auxDownload.IsSuccess);
        Assert.Equal(ValidPdfBytes, auxDownload.Value.Content);

        // Especialista autorizado sí descarga binario exacto.
        var specDownload = await download.ExecuteAsync(Mendoza, specUpload.Value.Id);
        Assert.True(specDownload.IsSuccess);
        Assert.Equal(ValidPdfBytes, specDownload.Value.Content);
    }

    [Fact]
    public async Task FailClosed_AccessControlUnavailable_Returns503_AndMetricsRequireSuperAdmin()
    {
        var store = new InMemoryDocumentStore();
        var tenantPort = new StubTenantAccessStatePort();
        var aclPort = new StubDocumentAccessControlPort { Unavailable = true };
        var clock = new FakeClock(DateTimeOffset.Parse("2026-11-25T16:00:00-06:00"));

        var list = new ListStudyDocumentsUseCase(store, tenantPort, aclPort);
        var res503 = await list.ExecuteAsync(Mendoza, null, null, null);
        Assert.False(res503.IsSuccess);
        Assert.Equal(503, res503.Error.HttpStatus);

        var metrics = new GetPlatformDocumentConsumptionMetricUseCase(store, clock);
        var clinicDenied = await metrics.ExecuteAsync(AdminNorte, null, null);
        Assert.Equal(403, clinicDenied.Error.HttpStatus);

        var zeroMetrics = await metrics.ExecuteAsync(SuperAdmin, "2025-01-01", "2025-01-31");
        Assert.True(zeroMetrics.IsSuccess);
        Assert.Equal("AVAILABLE", zeroMetrics.Value.Status);
        Assert.Equal(0, zeroMetrics.Value.Data!.TotalDocuments);
    }
}
