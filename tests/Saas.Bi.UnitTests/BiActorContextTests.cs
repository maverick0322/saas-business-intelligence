using System.Security.Claims;
using Saas.Bi.Api.Security;
using Xunit;

namespace Saas.Bi.UnitTests;

public sealed class BiActorContextTests
{
    [Fact]
    public void SuperAdmin_Without_Tenant_Creates_Global_Actor()
    {
        var accountId = Guid.NewGuid();
        var principal = CreatePrincipal(accountId.ToString(), BiRoles.SuperAdmin, tenantId: null);

        var ok = BiActorContext.TryCreateFromPrincipal(principal, out var actor);

        Assert.True(ok);
        Assert.NotNull(actor);
        Assert.Equal(accountId, actor.AccountId);
        Assert.True(actor.IsSuperAdmin);
        Assert.False(actor.IsAdminClinica);
        Assert.Null(actor.TenantId);
    }

    [Fact]
    public void AdminClinica_With_Tenant_Creates_Tenant_Actor()
    {
        var accountId = Guid.NewGuid();
        var tenantId = Guid.NewGuid();
        var principal = CreatePrincipal(accountId.ToString(), BiRoles.AdminClinica, tenantId.ToString());

        var ok = BiActorContext.TryCreateFromPrincipal(principal, out var actor);

        Assert.True(ok);
        Assert.NotNull(actor);
        Assert.True(actor.IsAdminClinica);
        Assert.False(actor.IsSuperAdmin);
        Assert.Equal(tenantId, actor.TenantId);
    }

    [Theory]
    [InlineData(BiRoles.Especialista)]
    [InlineData(BiRoles.Auxiliar)]
    public void Clinical_Staff_Roles_Are_Not_Authorized_For_Bi_Dashboards(string role)
    {
        var principal = CreatePrincipal(Guid.NewGuid().ToString(), role, Guid.NewGuid().ToString());

        var ok = BiActorContext.TryCreateFromPrincipal(principal, out var actor);

        Assert.True(ok);
        Assert.NotNull(actor);
        Assert.False(actor.IsSuperAdmin);
        Assert.False(actor.IsAdminClinica);
    }

    [Fact]
    public void SuperAdmin_With_Tenant_Claim_Fails()
    {
        var principal = CreatePrincipal(Guid.NewGuid().ToString(), BiRoles.SuperAdmin, Guid.NewGuid().ToString());

        Assert.False(BiActorContext.TryCreateFromPrincipal(principal, out _));
    }

    [Fact]
    public void Empty_Sub_Guid_Fails()
    {
        var principal = CreatePrincipal(Guid.Empty.ToString(), BiRoles.SuperAdmin, null);

        Assert.False(BiActorContext.TryCreateFromPrincipal(principal, out _));
    }

    private static ClaimsPrincipal CreatePrincipal(string sub, string role, string? tenantId)
    {
        var claims = new List<Claim>
        {
            new("sub", sub),
            new("role", role)
        };
        if (tenantId is not null)
        {
            claims.Add(new Claim("tenant_id", tenantId));
        }

        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer"));
    }
}
