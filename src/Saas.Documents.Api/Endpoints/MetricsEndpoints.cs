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
            .WithDescription(
                "Agrega cantidad de documentos (totalDocuments) y volumen registrado (totalSizeKb, suma de FileSizeKb calculado como Math.Max(1, Ceiling(bytes / 1024.0)) en KiB binarios) " +
                "filtrando por UploadedAtUtc en límites semiabiertos GMT-6, con desglose por tenant (byTenant) y cobertura explícita (coverage). No accede a binarios ni expone metadatos clínicos.")
            .Produces<PlatformDocumentConsumptionMetricResponse>(StatusCodes.Status200OK)
            .Produces<Microsoft.AspNetCore.Mvc.ProblemDetails>(StatusCodes.Status400BadRequest)
            .Produces(StatusCodes.Status401Unauthorized)
            .Produces<Microsoft.AspNetCore.Mvc.ProblemDetails>(StatusCodes.Status403Forbidden)
            .Produces<Microsoft.AspNetCore.Mvc.ProblemDetails>(StatusCodes.Status503ServiceUnavailable);
    }
}
