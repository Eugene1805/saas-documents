using Saas.Documents.Application.UseCases;

namespace Saas.Documents.Api.Endpoints;

internal static class MetricsEndpoints
{
    public static void MapMetricsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/v1/metrics")
            .WithTags("Metrics")
            .RequireAuthorization();

        group.MapGet("/platform/consumption", async (
                HttpContext httpContext,
                GetPlatformDocumentConsumptionMetricUseCase useCase,
                string? fromDateGmt6,
                string? toDateGmt6,
                CancellationToken cancellationToken) =>
            {
                if (!httpContext.User.TryGetActorContext(out var actor))
                {
                    return Results.Unauthorized();
                }

                var result = await useCase.ExecuteAsync(actor, fromDateGmt6, toDateGmt6, cancellationToken);
                return result.IsSuccess
                    ? Results.Ok(result.Value)
                    : ProblemDetailsMapper.ToProblem(result.Error, httpContext);
            })
            .WithName("GetPlatformDocumentConsumption")
            .WithSummary("KPI global DOCUMENT_CONSUMPTION para SuperAdmin en GMT-6 sin PII (CU-16)")
            .Produces<PlatformDocumentConsumptionMetricResponse>(StatusCodes.Status200OK);
    }
}
