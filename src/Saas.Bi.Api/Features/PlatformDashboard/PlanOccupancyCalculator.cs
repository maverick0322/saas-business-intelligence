using Saas.Bi.Api.Composition;
using Saas.Bi.Api.Integrations;
using Saas.Bi.Api.Integrations.Identity;
using Saas.Bi.Api.Integrations.Platform;

namespace Saas.Bi.Api.Features.PlatformDashboard;

internal static class PlanOccupancyCalculator
{
    public static bool IsCommerciallyEligible(TenantContractedCapacityDto tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);

        return !string.Equals(tenant.OperationalState, "PENDIENTE_ADMIN", StringComparison.Ordinal)
            && tenant.HasPlan
            && tenant.PlanId is Guid planId
            && planId != Guid.Empty
            && string.Equals(tenant.CommercialValidityStatus, PlatformCommercialValidityStatuses.Valid, StringComparison.Ordinal)
            && tenant.HasApplicableQuota
            && tenant.EffectiveMaxActiveAccounts is > 0;
    }

    public static KpiTaskResult Calculate(
        PlatformContractedCapacityDataDto capacityData,
        IdentityEnabledAccountsEnvelopeDto identityEnvelope)
    {
        ArgumentNullException.ThrowIfNull(capacityData);
        ArgumentNullException.ThrowIfNull(identityEnvelope);

        var eligibleTenants = capacityData.Tenants
            .Where(IsCommerciallyEligible)
            .ToList();

        if (eligibleTenants.Count == 0)
        {
            return KpiTaskResult.NotApplicable();
        }

        if (!string.Equals(identityEnvelope.Status, KpiStatus.Available, StringComparison.Ordinal)
            || identityEnvelope.Data is null)
        {
            return KpiTaskResult.Unavailable(BiErrorCodes.IdentityMetricsUnavailable);
        }

        var knownTenants = capacityData.Tenants.Select(t => t.TenantId).ToHashSet();
        var requiredEligibleIds = eligibleTenants.Select(t => t.TenantId).ToHashSet();
        var dataTenantIds = identityEnvelope.Data.ByTenant.Select(t => t.TenantId).ToArray();

        if (!ProviderCoverageValidator.IsAvailableCoverageValid(
                identityEnvelope.Coverage,
                dataTenantIds,
                knownTenants,
                requiredEligibleIds))
        {
            return KpiTaskResult.Unavailable(BiErrorCodes.IdentityMetricsIncompatiblePayload);
        }

        var enabledByTenant = identityEnvelope.Data.ByTenant
            .ToDictionary(x => x.TenantId, x => x.EnabledAccounts);

        return BuildOccupancyResult(eligibleTenants, enabledByTenant);
    }

    private static KpiTaskResult BuildOccupancyResult(
        IReadOnlyList<TenantContractedCapacityDto> eligibleTenants,
        IReadOnlyDictionary<Guid, long> enabledByTenant)
    {
        long totalEnabled = 0;
        long totalCapacity = 0;
        var planBuckets = new Dictionary<Guid, PlanOccupancyAccumulator>();

        foreach (var tenant in eligibleTenants)
        {
            if (!enabledByTenant.TryGetValue(tenant.TenantId, out var enabledAccounts))
            {
                return KpiTaskResult.Unavailable(BiErrorCodes.IdentityMetricsIncompatiblePayload);
            }

            var capacity = tenant.EffectiveMaxActiveAccounts!.Value;
            try
            {
                checked
                {
                    totalEnabled += enabledAccounts;
                    totalCapacity += capacity;
                }
            }
            catch (OverflowException)
            {
                return KpiTaskResult.Unavailable(BiErrorCodes.IdentityMetricsIncompatiblePayload);
            }

            var planId = tenant.PlanId!.Value;
            if (!planBuckets.TryGetValue(planId, out var bucket))
            {
                bucket = new PlanOccupancyAccumulator(planId, tenant.PlanCode!, tenant.PlanName!);
                planBuckets[planId] = bucket;
            }

            if (!bucket.TryAdd(enabledAccounts, capacity))
            {
                return KpiTaskResult.Unavailable(BiErrorCodes.IdentityMetricsIncompatiblePayload);
            }
        }

        if (totalCapacity <= 0)
        {
            return KpiTaskResult.NotApplicable();
        }

        var byPlan = planBuckets.Values
            .OrderBy(b => b.PlanCode, StringComparer.Ordinal)
            .Select(b => b.ToResponse())
            .ToArray();

        var data = new PlanOccupancyKpiData(
            eligibleTenants.Count,
            totalEnabled,
            totalCapacity,
            ComputePercentage(totalEnabled, totalCapacity),
            byPlan);

        return KpiTaskResult.Available(data);
    }

    private static decimal ComputePercentage(long numerator, long denominator) =>
        Math.Round(100m * numerator / denominator, 2, MidpointRounding.AwayFromZero);

    private sealed class PlanOccupancyAccumulator(Guid planId, string planCode, string planName)
    {
        public Guid PlanId { get; } = planId;
        public string PlanCode { get; } = planCode;
        public string PlanName { get; } = planName;
        private int _eligibleClinics;
        private long _enabledAccounts;
        private long _effectiveCapacity;

        public bool TryAdd(long enabled, long capacity)
        {
            try
            {
                checked
                {
                    _eligibleClinics++;
                    _enabledAccounts += enabled;
                    _effectiveCapacity += capacity;
                }
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        public PlanOccupancyItemResponse ToResponse() =>
            new(
                PlanId,
                PlanCode,
                PlanName,
                _eligibleClinics,
                _enabledAccounts,
                _effectiveCapacity,
                ComputePercentage(_enabledAccounts, _effectiveCapacity));
    }
}
