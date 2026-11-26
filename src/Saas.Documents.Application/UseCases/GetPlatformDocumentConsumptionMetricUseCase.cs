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

        var (totalDocuments, totalSizeKb) = await repository.GetPlatformConsumptionAsync(
            fromUtc,
            toExclusiveUtc,
            cancellationToken);

        return Result<PlatformDocumentConsumptionMetricResponse>.Success(
            new PlatformDocumentConsumptionMetricResponse(
                "DOCUMENT_CONSUMPTION",
                "AVAILABLE",
                new DocumentConsumptionDataDto(totalDocuments, totalSizeKb),
                Gmt6Clock.FormatIsoGmt6(clock.UtcNow),
                normalizedStart,
                normalizedEnd,
                null));
    }
}
