using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Features.PlatformDashboard;
using Saas.Bi.Api.Integrations;
using Saas.Bi.Api.Integrations.Identity;
using Saas.Bi.Api.Integrations.Platform;
using Xunit;

namespace Saas.Bi.UnitTests;

public sealed class PlanOccupancyCalculatorTests
{
    private static readonly Guid PlanA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid PlanB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid T1 = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid T2 = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid T3 = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact]
    public void Weighted_Average_Uses_Effective_Quota_Not_Plan_Nominal_And_Includes_Valid_Suspended()
    {
        // T1: ACTIVA, PlanA nominal=10, effective=4, enabled=3
        // T2: SUSPENDIDA, PlanB nominal=20, effective=6, enabled=3
        // T3: ACTIVA, EXPIRED (excluded even with quota=10)
        // Weighted = 100 * (3 + 3) / (4 + 6) = 60.00% (simple average would be (75 + 50)/2 = 62.5%)
        var capacity = BuildCapacity(
            MakeTenant(T1, "ACTIVA", PlanA, "PLAN_A", "Plan A", 10, 4, "VALID", true),
            MakeTenant(T2, "SUSPENDIDA", PlanB, "PLAN_B", "Plan B", 20, 6, "VALID", false),
            MakeTenant(T3, "ACTIVA", PlanA, "PLAN_A", "Plan A", 10, 10, "EXPIRED", false));

        var identity = BuildIdentity([T1, T2, T3], [(T1, 3), (T2, 3), (T3, 9)]);

        var result = PlanOccupancyCalculator.Calculate(capacity, identity);

        Assert.Equal(KpiTaskOutcome.Available, result.Outcome);
        var data = Assert.IsType<PlanOccupancyKpiData>(result.Data);
        Assert.Equal(2, data.EligibleClinics);
        Assert.Equal(6, data.EnabledAccounts);
        Assert.Equal(10, data.EffectiveCapacity);
        Assert.Equal(60.00m, data.OccupancyPercentage);
        Assert.Equal(2, data.ByPlan.Count);
        Assert.Equal(75.00m, data.ByPlan[0].OccupancyPercentage);
        Assert.Equal(50.00m, data.ByPlan[1].OccupancyPercentage);
    }

    [Fact]
    public void Occupancy_Above_100_Percent_Is_Not_Truncated()
    {
        var capacity = BuildCapacity(MakeTenant(T1, "ACTIVA", PlanA, "PLAN_A", "Plan A", 10, 4, "VALID", true));
        var identity = BuildIdentity([T1], [(T1, 6)]);

        var result = PlanOccupancyCalculator.Calculate(capacity, identity);

        Assert.Equal(KpiTaskOutcome.Available, result.Outcome);
        var data = Assert.IsType<PlanOccupancyKpiData>(result.Data);
        Assert.Equal(150.00m, data.OccupancyPercentage);
    }

    [Fact]
    public void Real_Zero_Enabled_Accounts_Returns_Available_Zero_Percent()
    {
        var capacity = BuildCapacity(MakeTenant(T1, "ACTIVA", PlanA, "PLAN_A", "Plan A", 10, 5, "VALID", true));
        var identity = BuildIdentity([T1], [(T1, 0)]);

        var result = PlanOccupancyCalculator.Calculate(capacity, identity);

        Assert.Equal(KpiTaskOutcome.Available, result.Outcome);
        var data = Assert.IsType<PlanOccupancyKpiData>(result.Data);
        Assert.Equal(0, data.EnabledAccounts);
        Assert.Equal(0.00m, data.OccupancyPercentage);
    }

    [Fact]
    public void Zero_Eligible_Clinics_Returns_NotApplicable()
    {
        var capacity = BuildCapacity(
            MakeTenant(T1, "PENDIENTE_ADMIN", null, null, null, null, null, "NOT_ASSIGNED", false),
            MakeTenant(T2, "ACTIVA", PlanA, "PLAN_A", "Plan A", 10, 5, "NOT_STARTED", false));
        var identity = BuildIdentity([T1], [(T1, 0)]);

        var result = PlanOccupancyCalculator.Calculate(capacity, identity);

        Assert.Equal(KpiTaskOutcome.NotApplicable, result.Outcome);
        Assert.Null(result.Data);
    }

    [Fact]
    public void Missing_Eligible_Tenant_Row_Or_Incomplete_Coverage_Returns_Unavailable()
    {
        var capacity = BuildCapacity(
            MakeTenant(T1, "ACTIVA", PlanA, "PLAN_A", "Plan A", 10, 5, "VALID", true),
            MakeTenant(T2, "ACTIVA", PlanA, "PLAN_A", "Plan A", 10, 5, "VALID", true));
        var identityMissingT2 = BuildIdentity([T1], [(T1, 2)]);

        var result = PlanOccupancyCalculator.Calculate(capacity, identityMissingT2);

        Assert.Equal(KpiTaskOutcome.Unavailable, result.Outcome);
        Assert.Null(result.Data);
    }

    [Fact]
    public void Overflow_In_Enabled_Accounts_Sum_Returns_Unavailable()
    {
        var capacity = BuildCapacity(
            MakeTenant(T1, "ACTIVA", PlanA, "PLAN_A", "Plan A", 10, 5, "VALID", true),
            MakeTenant(T2, "ACTIVA", PlanA, "PLAN_A", "Plan A", 10, 5, "VALID", true));
        var identity = BuildIdentity([T1, T2], [(T1, long.MaxValue), (T2, 1)], totalOverride: long.MaxValue);

        var result = PlanOccupancyCalculator.Calculate(capacity, identity);

        Assert.Equal(KpiTaskOutcome.Unavailable, result.Outcome);
        Assert.Null(result.Data);
    }

    [Fact]
    public void Pending_Admin_Tenant_In_Catalog_Does_Not_Cause_Unavailable()
    {
        var activeId = Guid.NewGuid();
        var pendingId = Guid.NewGuid();
        var planId = Guid.NewGuid();

        var capacity = BuildCapacity(
            MakeTenant(activeId, "ACTIVA", planId, "PRO", "Pro", 10, 10, PlatformCommercialValidityStatuses.Valid, true),
            MakeTenant(pendingId, "PENDIENTE_ADMIN", planId, "PRO", "Pro", 10, 10, PlatformCommercialValidityStatuses.Valid, false));

        var identity = BuildIdentity([activeId], [(activeId, 4)]);
        var result = PlanOccupancyCalculator.Calculate(capacity, identity);

        Assert.Equal(KpiTaskOutcome.Available, result.Outcome);
        var data = Assert.IsType<PlanOccupancyKpiData>(result.Data);
        Assert.Equal(1, data.EligibleClinics);
        Assert.Equal(4, data.EnabledAccounts);
        Assert.Equal(10, data.EffectiveCapacity);
    }

    private static PlatformContractedCapacityDataDto BuildCapacity(params TenantContractedCapacityDto[] tenants) =>
        new(tenants.Length, tenants.Count(t => t.HasPlan), tenants.Count(t => !t.HasPlan),
            tenants.Count(t => t.HasApplicableQuota), tenants.Count(t => !t.HasApplicableQuota),
            tenants.Sum(t => (long)(t.EffectiveMaxActiveAccounts ?? 0)),
            [], tenants);

    private static TenantContractedCapacityDto MakeTenant(
        Guid id, string opState, Guid? planId, string? planCode, string? planName,
        int? planMax, int? effectiveQuota, string validity, bool mayAuth) =>
        new(id, $"pub-{id:N}"[..10], $"Clinic {id:N}"[..12], opState,
            planId.HasValue, planId, planCode, planName, planMax,
            effectiveQuota.HasValue, effectiveQuota,
            planId.HasValue ? new DateOnly(2026, 1, 1) : null,
            planId.HasValue ? new DateOnly(2027, 1, 1) : null,
            validity, mayAuth);

    private static IdentityEnabledAccountsEnvelopeDto BuildIdentity(
        Guid[] coveredIds,
        (Guid TenantId, long Count)[] rows,
        long? totalOverride = null) =>
        new(
            IdentityMetricsClient.ExpectedKpiKey,
            KpiStatus.Available,
            new IdentityEnabledAccountsDataDto(
                totalOverride ?? rows.Sum(r => r.Count),
                rows.Select(r => new TenantEnabledAccountsDto(r.TenantId, r.Count)).ToArray()),
            new ProviderCoverageDto(
                ProviderCoverageValidator.ExpectedSource,
                false,
                coveredIds.Length,
                coveredIds.Length,
                coveredIds,
                []),
            "2026-12-02T12:00:00-06:00",
            null);
}
