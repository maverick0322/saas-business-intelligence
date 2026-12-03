using System.Security.Claims;

namespace Saas.Bi.Api.Security;

public sealed record BiActorContext(
    Guid AccountId,
    string Role,
    Guid? TenantId)
{
    public bool IsSuperAdmin =>
        string.Equals(Role, BiRoles.SuperAdmin, StringComparison.Ordinal) && TenantId is null;

    public bool IsAdminClinica =>
        string.Equals(Role, BiRoles.AdminClinica, StringComparison.Ordinal)
        && TenantId is Guid tenantId
        && tenantId != Guid.Empty;

    public static bool TryCreateFromPrincipal(ClaimsPrincipal? principal, out BiActorContext? actor)
    {
        actor = null;
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return false;
        }

        if (!TryGetSingleClaimValue(principal, "sub", out var subRaw)
            || !Guid.TryParse(subRaw, out var accountId)
            || accountId == Guid.Empty)
        {
            return false;
        }

        if (!TryGetSingleClaimValue(principal, "role", out var role)
            || !BiRoles.IsKnown(role))
        {
            return false;
        }

        var tenantClaims = principal.FindAll("tenant_id").ToList();
        if (string.Equals(role, BiRoles.SuperAdmin, StringComparison.Ordinal))
        {
            if (tenantClaims.Count > 0)
            {
                return false;
            }

            actor = new BiActorContext(accountId, role, null);
            return true;
        }

        if (tenantClaims.Count != 1
            || !Guid.TryParse(tenantClaims[0].Value, out var tenantId)
            || tenantId == Guid.Empty)
        {
            return false;
        }

        actor = new BiActorContext(accountId, role, tenantId);
        return true;
    }

    private static bool TryGetSingleClaimValue(ClaimsPrincipal principal, string claimType, out string value)
    {
        value = string.Empty;
        var claims = principal.FindAll(claimType).ToList();
        if (claims.Count != 1 || string.IsNullOrWhiteSpace(claims[0].Value))
        {
            return false;
        }

        value = claims[0].Value;
        return true;
    }
}

internal static class BiActorHttpContextExtensions
{
    private const string ActorItemKey = "__BiActorContext";

    public static void SetBiActorContext(this HttpContext context, BiActorContext actor)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(actor);
        context.Items[ActorItemKey] = actor;
    }

    public static bool TryGetBiActorContext(this HttpContext context, out BiActorContext? actor)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context.Items.TryGetValue(ActorItemKey, out var value)
            && value is BiActorContext stored)
        {
            actor = stored;
            return true;
        }

        return BiActorContext.TryCreateFromPrincipal(context.User, out actor);
    }

    public static bool TryExtractBearerToken(this HttpContext context, out string token)
    {
        ArgumentNullException.ThrowIfNull(context);

        token = string.Empty;
        var header = context.Request.Headers.Authorization.ToString();
        const string prefix = "Bearer ";
        if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var candidate = header[prefix.Length..].Trim();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        token = candidate;
        return true;
    }
}
