using Saas.Documents.Application.Ports;
using Saas.Documents.Domain.Common;
using Saas.Documents.Domain.Policies;
using Saas.Documents.Domain.ValueObjects;

namespace Saas.Documents.Application.UseCases;

public sealed class GetPlatformDocumentConsumptionMetricUseCase(
    IDocumentRepository repository,
    IClockPort clock)
{
    public async Task<Result<PlatformDocumentConsumptionMetricResponse>> ExecuteAsync(
        DocumentActorContext actor,
        string? fromDateGmt6,
        string? toDateGmt6,
        CancellationToken cancellationToken = default)
    {
        var roleCheck = DocumentPolicy.RequirePlatformMetricsRole(actor);
        if (!roleCheck.IsSuccess)
        {
            return Result<PlatformDocumentConsumptionMetricResponse>.Failure(roleCheck.Error!);
        }

        DateTimeOffset? fromUtc = null;
        DateTimeOffset? toExclusiveUtc = null;
        string? normalizedStart = null;
        string? normalizedEnd = null;

        if (!string.IsNullOrWhiteSpace(fromDateGmt6) || !string.IsNullOrWhiteSpace(toDateGmt6))
        {
            if (!Gmt6Clock.TryParseGmt6Date(fromDateGmt6, out var startDate) ||
                !Gmt6Clock.TryParseGmt6Date(toDateGmt6, out var endDate) ||
                startDate > endDate)
            {
                return Result<PlatformDocumentConsumptionMetricResponse>.Failure(
                    "INVALID_METRICS_PERIOD",
                    "Los parámetros fromDateGmt6 y toDateGmt6 deben tener formato YYYY-MM-DD válido y from <= to.",
                    400);
            }

            (fromUtc, toExclusiveUtc) = Gmt6Clock.ToUtcDayBounds(startDate, endDate);
            normalizedStart = Gmt6Clock.FormatDateGmt6(startDate);
            normalizedEnd = Gmt6Clock.FormatDateGmt6(endDate);
        }

        var snapshot = await repository.GetPlatformConsumptionByTenantAsync(
            fromUtc,
            toExclusiveUtc,
            cancellationToken);

        var evaluatedAtGmt6 = Gmt6Clock.FormatIsoGmt6(clock.UtcNow);
        var coveredOrdered = snapshot.CoveredTenants
            .OrderBy(t => t.TenantId)
            .ToList();
        var unavailableIds = snapshot.UnavailableTenantIds
            .Distinct()
            .OrderBy(id => id)
            .ToList();
        var coveredIds = coveredOrdered.Select(t => t.TenantId).ToList();
        var configuredCount = coveredIds.Count + unavailableIds.Count;

        var coverage = new TenantCoverageDto(
            "CONFIGURED_TENANT_DATABASES",
            IsAuthoritativeGlobal: false,
            ConfiguredTenantCount: configuredCount,
            CoveredTenantCount: coveredIds.Count,
            CoveredTenantIds: coveredIds,
            UnavailableTenantIds: unavailableIds);

        if (configuredCount == 0)
        {
            return Result<PlatformDocumentConsumptionMetricResponse>.Success(
                new PlatformDocumentConsumptionMetricResponse(
                    "DOCUMENT_CONSUMPTION",
                    "UNAVAILABLE",
                    Data: null,
                    coverage,
                    evaluatedAtGmt6,
                    normalizedStart,
                    normalizedEnd,
                    "NO_CONFIGURED_TENANT_DATABASES"));
        }

        if (unavailableIds.Count > 0)
        {
            return Result<PlatformDocumentConsumptionMetricResponse>.Success(
                new PlatformDocumentConsumptionMetricResponse(
                    "DOCUMENT_CONSUMPTION",
                    "UNAVAILABLE",
                    Data: null,
                    coverage,
                    evaluatedAtGmt6,
                    normalizedStart,
                    normalizedEnd,
                    "ONE_OR_MORE_TENANT_DATABASES_UNAVAILABLE"));
        }

        var totalDocuments = 0L;
        var totalSizeKb = 0L;
        var byTenant = new List<TenantDocumentConsumptionDto>(coveredOrdered.Count);

        foreach (var item in coveredOrdered)
        {
            totalDocuments = checked(totalDocuments + item.TotalDocuments);
            totalSizeKb = checked(totalSizeKb + item.TotalSizeKb);
            byTenant.Add(new TenantDocumentConsumptionDto(item.TenantId, item.TotalDocuments, item.TotalSizeKb));
        }

        return Result<PlatformDocumentConsumptionMetricResponse>.Success(
            new PlatformDocumentConsumptionMetricResponse(
                "DOCUMENT_CONSUMPTION",
                "AVAILABLE",
                new DocumentConsumptionDataDto(totalDocuments, totalSizeKb, byTenant),
                coverage,
                evaluatedAtGmt6,
                normalizedStart,
                normalizedEnd,
                null));
    }
}
