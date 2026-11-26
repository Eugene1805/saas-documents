using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Saas.Documents.Domain.ValueObjects;

namespace Saas.Documents.Api.Endpoints;

internal static class ClaimsPrincipalExtensions
{
    public static bool TryGetActorContext(this ClaimsPrincipal user, out DocumentActorContext actor)
    {
        actor = default!;

        var subClaim = user.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!Guid.TryParse(subClaim, out var accountId) || accountId == Guid.Empty)
        {
            return false;
        }

        var roleClaim = user.FindFirstValue("role")
            ?? user.FindFirstValue(ClaimTypes.Role);
        if (string.IsNullOrWhiteSpace(roleClaim) ||
            int.TryParse(roleClaim.Trim(), out _) ||
            !Enum.TryParse<OrgRole>(roleClaim.Trim(), ignoreCase: true, out var role) ||
            !Enum.IsDefined(role))
        {
            return false;
        }

        Guid? tenantId = null;
        var tenantClaim = user.FindFirstValue("tenant_id");
        if (!string.IsNullOrWhiteSpace(tenantClaim))
        {
            if (!Guid.TryParse(tenantClaim.Trim(), out var parsedTenantId) || parsedTenantId == Guid.Empty)
            {
                return false;
            }

            tenantId = parsedTenantId;
        }

        // IDENTITY-SEC-01 §4.2: SUPER_ADMIN no debe incluir tenant_id; cuentas clínicas lo exigen.
        if (role == OrgRole.SUPER_ADMIN && tenantId is not null)
        {
            return false;
        }

        if (role != OrgRole.SUPER_ADMIN && tenantId is null)
        {
            return false;
        }

        var fullName = user.FindFirstValue("full_name")
            ?? user.FindFirstValue(ClaimTypes.Name)
            ?? "Usuario";

        actor = new DocumentActorContext(accountId, tenantId, role, fullName);
        return true;
    }
}
