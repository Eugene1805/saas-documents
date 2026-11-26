using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

namespace Saas.Documents.Api.OpenApi;

internal static class OpenApiExtensions
{
    public static IServiceCollection AddDocumentsOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi("v1", options =>
        {
            options.AddDocumentTransformer<DocumentsOpenApiDocumentTransformer>();
        });

        return services;
    }

    public static void MapDocumentsOpenApi(this WebApplication app)
    {
        var openApiEnabled = app.Environment.IsDevelopment() ||
            app.Configuration.GetValue("OpenApi:Enabled", false);

        if (!openApiEnabled)
        {
            return;
        }

        app.MapOpenApi();
        app.MapScalarApiReference(options =>
        {
            options.WithTitle("Vital - saas-documents API v1");
        });
    }
}

internal sealed class DocumentsOpenApiDocumentTransformer(
    IAuthenticationSchemeProvider authenticationSchemeProvider) : IOpenApiDocumentTransformer
{
    public async Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Info = new OpenApiInfo
        {
            Title = "Vital - saas-documents API",
            Version = "v1",
            Description = "Microservicio documental de estudios PDF (CU-04, CU-10, CU-16 en GMT-6) con aislamiento físico por clínica y validación JWT RS256 (IDENTITY-SEC-01).",
        };

        var schemes = await authenticationSchemeProvider.GetAllSchemesAsync();
        if (!schemes.Any(s => string.Equals(s.Name, "Bearer", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>(StringComparer.Ordinal);
        document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Access Token JWT RS256 emitido por saas-identity (/v1/auth/login o /v1/auth/platform/login).",
        };

        var requirement = new OpenApiSecurityRequirement
        {
            [new OpenApiSecuritySchemeReference("Bearer", document)] = [],
        };

        foreach (var (pathKey, pathItem) in document.Paths)
        {
            if (pathItem.Operations is null || !pathKey.StartsWith("/v1/", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var operation in pathItem.Operations.Values)
            {
                operation.Security ??= [];
                operation.Security.Add(requirement);
            }
        }
    }
}
