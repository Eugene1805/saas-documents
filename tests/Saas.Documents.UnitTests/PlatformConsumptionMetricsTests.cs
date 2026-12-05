using Saas.Documents.Application.Ports;
using Saas.Documents.Application.UseCases;
using Saas.Documents.Domain.Entities;
using Saas.Documents.Domain.ValueObjects;

namespace Saas.Documents.UnitTests;

public sealed class PlatformConsumptionMetricsTests
{
    private static readonly Guid TenantAId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TenantBId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TenantZeroId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly DocumentActorContext SuperAdmin = new(
        Guid.Parse("90000000-0000-0000-0000-000000000001"),
        null,
        OrgRole.SUPER_ADMIN,
        "Super Admin");

    private sealed class LargeVolumeStubRepository : IDocumentRepository
    {
        public Task<ClinicalStudyDocument?> GetByIdAsync(Guid tenantId, Guid documentId, CancellationToken cancellationToken = default, IReadOnlySet<Guid>? authorizedPatientIds = null) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<ClinicalStudyDocument>> ListAsync(Guid tenantId, IReadOnlySet<Guid> authorizedPatientIds, Guid? uploadedByAccountIdFilter, Guid? recordIdFilter, Guid? patientIdFilter, Guid? encounterIdFilter, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task AddWithPdfAsync(ClinicalStudyDocument document, ReadOnlyMemory<byte> pdfBytes, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task RecordAuditEventAsync(DocumentAccessAuditEvent auditEvent, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<(int TotalDocuments, long TotalSizeKb)> GetPlatformConsumptionAsync(DateTimeOffset? fromUtc, DateTimeOffset? toExclusiveUtc, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PlatformDocumentConsumptionSnapshot> GetPlatformConsumptionByTenantAsync(
            DateTimeOffset? fromUtc,
            DateTimeOffset? toExclusiveUtc,
            CancellationToken cancellationToken = default)
        {
            var covered = new List<TenantDocumentConsumptionCount>
            {
                new(TenantBId, 2_000_000_000L, 6_000_000_000L),
                new(TenantAId, 1_500_000_000L, 4_500_000_000L),
            };
            return Task.FromResult(new PlatformDocumentConsumptionSnapshot(covered, []));
        }
    }

    private static ClinicalStudyDocument MakeDoc(Guid tenantId, int sizeKb, DateTimeOffset uploadedAtUtc) =>
        ClinicalStudyDocument.Create(
            Guid.NewGuid(),
            tenantId,
            Guid.NewGuid(),
            Guid.NewGuid(),
            null,
            "Estudio",
            "estudio.pdf",
            sizeKb * 1024L,
            sizeKb,
            new string('a', 64),
            null,
            new DocumentActorContext(Guid.NewGuid(), tenantId, OrgRole.ESPECIALISTA, "Dr. Prueba"),
            uploadedAtUtc);

    [Fact]
    public async Task ExecuteAsync_MultipleTenantsAndZeroClinicAndGmt6Bounds_ReturnsCoherentBreakdown()
    {
        var store = new InMemoryDocumentStore();
        store.ConfiguredTenantIds.AddRange([TenantZeroId, TenantBId]); // TenantAId already present

        store.Documents.Add(MakeDoc(TenantAId, 12, DateTimeOffset.Parse("2026-11-20T00:00:00-06:00").ToUniversalTime())); // included
        store.Documents.Add(MakeDoc(TenantAId, 8, DateTimeOffset.Parse("2026-11-21T00:00:00-06:00").ToUniversalTime()));  // excluded (end exclusive)
        store.Documents.Add(MakeDoc(TenantBId, 25, DateTimeOffset.Parse("2026-11-20T23:59:59-06:00").ToUniversalTime())); // included

        var clock = new FakeClock(DateTimeOffset.Parse("2026-12-02T20:05:00-06:00"));
        var sut = new GetPlatformDocumentConsumptionMetricUseCase(store, clock);

        var result = await sut.ExecuteAsync(SuperAdmin, "2026-11-20", "2026-11-20");

        Assert.True(result.IsSuccess);
        Assert.Equal("DOCUMENT_CONSUMPTION", result.Value.KpiKey);
        Assert.Equal("AVAILABLE", result.Value.Status);
        Assert.Null(result.Value.Reason);
        Assert.NotNull(result.Value.Data);
        Assert.Equal(2L, result.Value.Data.TotalDocuments);
        Assert.Equal(37L, result.Value.Data.TotalSizeKb);
        Assert.Equal(3, result.Value.Data.ByTenant.Count);

        var tA = result.Value.Data.ByTenant.Single(t => t.TenantId == TenantAId);
        var tB = result.Value.Data.ByTenant.Single(t => t.TenantId == TenantBId);
        var tZ = result.Value.Data.ByTenant.Single(t => t.TenantId == TenantZeroId);
        Assert.Equal((1L, 12L), (tA.TotalDocuments, tA.TotalSizeKb));
        Assert.Equal((1L, 25L), (tB.TotalDocuments, tB.TotalSizeKb));
        Assert.Equal((0L, 0L), (tZ.TotalDocuments, tZ.TotalSizeKb));

        Assert.Equal(3, result.Value.Coverage.ConfiguredTenantCount);
        Assert.Equal(3, result.Value.Coverage.CoveredTenantCount);
        Assert.Empty(result.Value.Coverage.UnavailableTenantIds);
    }

    [Fact]
    public async Task ExecuteAsync_LargeCountsAndVolumesExceedingIntMax_DoNotOverflow()
    {
        var clock = new FakeClock(DateTimeOffset.Parse("2026-12-02T20:05:00-06:00"));
        var sut = new GetPlatformDocumentConsumptionMetricUseCase(new LargeVolumeStubRepository(), clock);

        var result = await sut.ExecuteAsync(SuperAdmin, null, null);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value.Data);
        Assert.Equal(3_500_000_000L, result.Value.Data.TotalDocuments);
        Assert.Equal(10_500_000_000L, result.Value.Data.TotalSizeKb);
    }

    [Fact]
    public async Task ExecuteAsync_UnavailableTenantDatabase_ReturnsUnavailableWithNullData()
    {
        var store = new InMemoryDocumentStore();
        store.ConfiguredTenantIds.Add(TenantBId);
        store.UnavailableTenantIds.Add(TenantBId);

        var clock = new FakeClock(DateTimeOffset.Parse("2026-12-02T20:05:00-06:00"));
        var sut = new GetPlatformDocumentConsumptionMetricUseCase(store, clock);

        var result = await sut.ExecuteAsync(SuperAdmin, null, null);

        Assert.True(result.IsSuccess);
        Assert.Equal("UNAVAILABLE", result.Value.Status);
        Assert.Null(result.Value.Data);
        Assert.Equal("ONE_OR_MORE_TENANT_DATABASES_UNAVAILABLE", result.Value.Reason);
        Assert.Equal([TenantAId], result.Value.Coverage.CoveredTenantIds);
        Assert.Equal([TenantBId], result.Value.Coverage.UnavailableTenantIds);
    }

    [Fact]
    public async Task ExecuteAsync_NoConfiguredTenants_ReturnsUnavailable()
    {
        var store = new InMemoryDocumentStore();
        store.ConfiguredTenantIds.Clear();

        var clock = new FakeClock(DateTimeOffset.Parse("2026-12-02T20:05:00-06:00"));
        var sut = new GetPlatformDocumentConsumptionMetricUseCase(store, clock);

        var result = await sut.ExecuteAsync(SuperAdmin, null, null);

        Assert.True(result.IsSuccess);
        Assert.Equal("UNAVAILABLE", result.Value.Status);
        Assert.Null(result.Value.Data);
        Assert.Equal("NO_CONFIGURED_TENANT_DATABASES", result.Value.Reason);
    }
}
