using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Saas.Documents.Api.Endpoints;
using Saas.Documents.Api.Grpc;
using Saas.Documents.Api.OpenApi;
using Saas.Documents.Infrastructure;
using Saas.Documents.Infrastructure.Persistence;
using Saas.Documents.Infrastructure.Security;

var builder = WebApplication.CreateBuilder(args);
var requireIntegrated = !builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing");

var httpPort = builder.Configuration.GetValue("Ports:Http", 8080);
var internalGrpcOptions = InternalGrpcOptions.FromConfiguration(builder.Configuration);
var grpcMaterial = internalGrpcOptions.ValidateAndLoadMaterial(httpPort, TimeProvider.System);

builder.WebHost.ConfigureKestrel(options =>
{
    options.ListenAnyIP(httpPort, listen => listen.Protocols = HttpProtocols.Http1);
    options.Limits.MaxRequestBodySize = 12 * 1024 * 1024;

    if (grpcMaterial is not null)
    {
        options.Listen(grpcMaterial.BindAddress, grpcMaterial.Port, listen =>
        {
            listen.Protocols = HttpProtocols.Http2;
            listen.UseHttps(grpcMaterial.ServerCertificate);
        });
    }
});

if (grpcMaterial is not null)
{
    builder.Services.AddSingleton(internalGrpcOptions);
    builder.Services.AddSingleton(grpcMaterial);
    builder.Services.AddSingleton(sp => new InternalGrpcConsumerAuthenticator(grpcMaterial.ConsumerFingerprints));
    builder.Services.AddGrpc();
}

builder.Services.Configure<FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = 12 * 1024 * 1024;
});

builder.Services.AddDocumentsInfrastructure(builder.Configuration, requireIntegrated);

JwtSecurityTokenHandler.DefaultMapInboundClaims = false;

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

builder.Services
    .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<JwtPublicKeyMaterial>((options, publicKeyMaterial) =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = publicKeyMaterial.CreateTokenValidationParameters();
    });

builder.Services.AddAuthorization();
builder.Services.AddExceptionHandler<TenantDatabaseExceptionHandler>();
builder.Services.AddProblemDetails();

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? ["http://localhost:5173", "http://127.0.0.1:5173", "http://localhost:4173", "http://127.0.0.1:4173"];

builder.Services.AddCors(options =>
{
    options.AddPolicy("VitalFrontend", policy =>
    {
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .WithExposedHeaders("Content-Disposition", "ETag");
    });
});

builder.Services.AddDocumentsOpenApi();

WebApplication app;
try
{
    app = builder.Build();
}
catch
{
    grpcMaterial?.Dispose();
    throw;
}

if (grpcMaterial is not null)
{
    app.Lifetime.ApplicationStopped.Register(grpcMaterial.Dispose);
    app.MapGrpcService<TenantPreparationGrpcService>().AllowAnonymous().RequireHost($"*:{grpcMaterial.Port}");
}

await InitializeDatabaseWithRetryAsync(app.Services, requireIntegrated, app.Logger);

app.UseExceptionHandler();
app.UseCors("VitalFrontend");
app.UseAuthentication();
app.UseAuthorization();

app.MapDocumentsOpenApi();
app.MapHealthEndpoints();
app.MapDocumentEndpoints();
app.MapMetricsEndpoints();

app.Run();

static async Task InitializeDatabaseWithRetryAsync(
    IServiceProvider services,
    bool isProduction,
    ILogger logger)
{
    const int maxAttempts = 10;
    for (var attempt = 1; attempt <= maxAttempts; attempt++)
    {
        try
        {
            using var scope = services.CreateScope();
            var initializer = scope.ServiceProvider.GetRequiredService<DocumentsDbInitializer>();
            await initializer.InitializeConfiguredTenantsAsync(isProduction);
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException && attempt < maxAttempts)
        {
            logger.LogWarning(
                ex,
                "Base de datos aún no disponible al inicializar Documents (intento {Attempt}/{MaxAttempts}).",
                attempt,
                maxAttempts);
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }
}

public partial class Program;
