using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Saas.Documents.Application.Ports;
using Saas.Documents.Application.UseCases;
using Saas.Documents.Infrastructure.AccessControl;
using Saas.Documents.Infrastructure.Persistence;
using Saas.Documents.Infrastructure.Persistence.Repositories;
using Saas.Documents.Infrastructure.Persistence.Tenancy;
using Saas.Documents.Infrastructure.Platform;
using Saas.Documents.Infrastructure.Security;
using Saas.Contracts.PlatformIdentity.V1;
using Saas.Contracts.ClinicalAccess.V1;

namespace Saas.Documents.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddDocumentsInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        bool isProduction = false)
    {
        var jwtSection = configuration.GetSection(JwtOptions.SectionName);
        if (!string.IsNullOrWhiteSpace(jwtSection["SigningKey"]))
        {
            throw new InvalidOperationException(
                "IDENTITY-SEC-01: La configuración heredada Jwt:SigningKey (HS256) ya no es admitida. Configura Jwt:PublicKeyPem o Jwt:PublicKeyPemPath.");
        }

        if (!string.IsNullOrWhiteSpace(jwtSection["PrivateKeyPem"]) ||
            !string.IsNullOrWhiteSpace(jwtSection["PrivateKeyPemPath"]))
        {
            throw new InvalidOperationException(
                "IDENTITY-SEC-01: saas-documents es un servicio consumidor y no debe recibir Jwt:PrivateKeyPem ni Jwt:PrivateKeyPemPath.");
        }

        services.Configure<JwtOptions>(jwtSection);
        var jwtOptions = jwtSection.Get<JwtOptions>() ?? new JwtOptions();
        services.AddSingleton(JwtPublicKeyMaterial.Create(jwtOptions));

        services.Configure<PlatformOptions>(configuration.GetSection(PlatformOptions.SectionName));
        services.Configure<AccessControlOptions>(configuration.GetSection(AccessControlOptions.SectionName));
        var databasesSection = configuration.GetSection(TenantDatabasesOptions.SectionName);
        services.Configure<TenantDatabasesOptions>(databasesSection);
        if (isProduction)
        {
            services.AddOptions<TenantDatabasesOptions>()
                .Validate(options => options.RequireVerifyFull && options.EnforceDestinationPolicy &&
                    options.ExpectedDatabaseName == TenantDatabasesOptions.DefaultDatabaseName &&
                    options.ExpectedUsername == TenantDatabasesOptions.DefaultUsername,
                    "Production requires VerifyFull and the service-private PostgreSQL destination.")
                .ValidateOnStart();
        }

        services.AddSingleton<PostgreSqlTlsTrustResolver>();
        services.AddSingleton<ITenantConnectionResolver, TenantConnectionResolver>();
        services.AddSingleton<TenantDataSourcePool>();
        services.AddSingleton<ITenantDocumentsDbContextFactory, NpgsqlTenantDocumentsDbContextFactory>();
        services.AddSingleton<ITenantDatabaseMigratorPort, EfTenantDatabaseMigrator>();
        services.AddScoped<TenantDocumentsDbContextAccessor>();

        services.AddSingleton<IClockPort, SystemClockAdapter>();
        services.AddScoped<IDocumentRepository, EfDocumentRepository>();
        services.AddScoped<IDocumentBinaryStoragePort, PostgresTenantBlobStorageAdapter>();
        if (InternalGrpcClient<TenantAccessService.TenantAccessServiceClient>.IsIntegrated(configuration, "Platform", isProduction))
        {
            InternalGrpcClient<TenantAccessService.TenantAccessServiceClient>.Register(services, configuration, "Platform");
            services.AddScoped<ITenantAccessStatePort, GrpcTenantAccessStateAdapter>();
        }
        else
        {
            services.AddScoped<ITenantAccessStatePort, LocalTenantAccessStateAdapter>();
        }
        if (InternalGrpcClient<ClinicalAccessService.ClinicalAccessServiceClient>.IsIntegrated(configuration, "AccessControl", isProduction))
        {
            InternalGrpcClient<ClinicalAccessService.ClinicalAccessServiceClient>.Register(services, configuration, "AccessControl");
            services.AddScoped<IDocumentAccessControlPort, GrpcDocumentAccessControlAdapter>();
        }
        else
        {
            services.AddScoped<IDocumentAccessControlPort, LocalDocumentAccessControlAdapter>();
        }
        services.AddScoped<DocumentsDbInitializer>();

        services.AddScoped<UploadStudyDocumentUseCase>();
        services.AddScoped<ListStudyDocumentsUseCase>();
        services.AddScoped<GetStudyDocumentByIdUseCase>();
        services.AddScoped<DownloadStudyDocumentContentUseCase>();
        services.AddScoped<GetPlatformDocumentConsumptionMetricUseCase>();

        return services;
    }
}
