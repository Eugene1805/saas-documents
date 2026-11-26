namespace Saas.Documents.Infrastructure.Security;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; init; } = "saas-identity";
    public string Audience { get; init; } = "vital-saas";
    public string PublicKeyPem { get; init; } = string.Empty;
    public string PublicKeyPemPath { get; init; } = string.Empty;
    public string? KeyId { get; init; }
}
