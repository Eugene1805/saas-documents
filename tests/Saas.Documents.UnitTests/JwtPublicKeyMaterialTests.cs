using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Saas.Documents.Infrastructure;
using Saas.Documents.Infrastructure.Security;

namespace Saas.Documents.UnitTests;

public sealed class JwtPublicKeyMaterialTests
{
    private static readonly string PrivatePem;
    private static readonly string PublicPem;

    static JwtPublicKeyMaterialTests()
    {
        using var rsa = RSA.Create(2048);
        PrivatePem = rsa.ExportPkcs8PrivateKeyPem();
        PublicPem = rsa.ExportSubjectPublicKeyInfoPem();
    }

    [Fact]
    public void Create_AcceptsInlineAndFilePublicKey_AndEnforcesRs256Only()
    {
        var escaped = PublicPem
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);

        var inlineMaterial = JwtPublicKeyMaterial.Create(new JwtOptions
        {
            Issuer = "saas-identity",
            Audience = "vital-saas",
            PublicKeyPem = escaped,
        });

        var tempFile = Path.GetTempFileName();
        try
        {
            File.WriteAllText(tempFile, PublicPem);
            var fileMaterial = JwtPublicKeyMaterial.Create(new JwtOptions
            {
                Issuer = "saas-identity",
                Audience = "vital-saas",
                PublicKeyPemPath = tempFile,
            });
            Assert.Equal(inlineMaterial.ExportPublicKeyPem(), fileMaterial.ExportPublicKeyPem());
        }
        finally
        {
            File.Delete(tempFile);
        }

        var validation = inlineMaterial.CreateTokenValidationParameters();
        Assert.Equal([SecurityAlgorithms.RsaSha256], validation.ValidAlgorithms);

        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var now = DateTime.UtcNow;
        using var signingRsa = RSA.Create();
        signingRsa.ImportFromPem(PrivatePem);
        var creds = new SigningCredentials(
            new RsaSecurityKey(signingRsa.ExportParameters(true)),
            SecurityAlgorithms.RsaSha256);

        var rs256Token = handler.WriteToken(new JwtSecurityToken(
            issuer: "saas-identity",
            audience: "vital-saas",
            claims: [new Claim("sub", Guid.NewGuid().ToString()), new Claim("role", "ESPECIALISTA"), new Claim("tenant_id", Guid.NewGuid().ToString())],
            notBefore: now.AddSeconds(-5),
            expires: now.AddMinutes(15),
            signingCredentials: creds));

        handler.ValidateToken(rs256Token, validation, out var validated);
        Assert.Equal(SecurityAlgorithms.RsaSha256, ((JwtSecurityToken)validated).Header.Alg);

        var hs256Token = handler.WriteToken(new JwtSecurityToken(
            issuer: "saas-identity",
            audience: "vital-saas",
            claims: [new Claim("sub", Guid.NewGuid().ToString()), new Claim("role", "ESPECIALISTA")],
            notBefore: now.AddSeconds(-5),
            expires: now.AddMinutes(15),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(PublicPem)), SecurityAlgorithms.HmacSha256)));
        Assert.ThrowsAny<SecurityTokenException>(() => handler.ValidateToken(hs256Token, validation, out _));
    }

    [Fact]
    public void Create_AndDi_RejectPrivateKeys_WeakKeys_AndLegacyHs256()
    {
        Assert.Throws<InvalidOperationException>(() => JwtPublicKeyMaterial.Create(new JwtOptions { PublicKeyPem = PrivatePem }));

        using var weakRsa = RSA.Create(1024);
        Assert.Throws<InvalidOperationException>(() => JwtPublicKeyMaterial.Create(new JwtOptions { PublicKeyPem = weakRsa.ExportSubjectPublicKeyInfoPem() }));

        var legacyConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:SigningKey"] = "LegacySecretMustFailClosed_AtLeast32Bytes!",
                ["Jwt:PublicKeyPem"] = PublicPem,
            })
            .Build();
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddDocumentsInfrastructure(legacyConfig));
    }
}
