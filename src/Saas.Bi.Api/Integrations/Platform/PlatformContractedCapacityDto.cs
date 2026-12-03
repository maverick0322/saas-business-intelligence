namespace Saas.Bi.Api.Integrations.Platform;

public static class PlatformCommercialValidityStatuses
{
    public const string NotAssigned = "NOT_ASSIGNED";
    public const string NotStarted = "NOT_STARTED";
    public const string Valid = "VALID";
    public const string Expired = "EXPIRED";

    public static bool IsValid(string? status) =>
        status is NotAssigned or NotStarted or Valid or Expired;
}

public sealed record PlanContractedCapacityDto(
    Guid PlanId,
    string PlanCode,
    string PlanName,
    int PlanMaxActiveAccounts,
    long TenantCount,
    long TotalEffectiveMaxActiveAccounts);

public sealed record TenantContractedCapacityDto(
    Guid TenantId,
    string PublicId,
    string Name,
    string OperationalState,
    bool HasPlan,
    Guid? PlanId,
    string? PlanCode,
    string? PlanName,
    int? PlanMaxActiveAccounts,
    bool HasApplicableQuota,
    int? EffectiveMaxActiveAccounts,
    DateOnly? ValidFrom,
    DateOnly? ValidUntil,
    string CommercialValidityStatus,
    bool MayAuthenticate);

public sealed record PlatformContractedCapacityDataDto(
    long TotalTenants,
    long TenantsWithPlan,
    long TenantsWithoutPlan,
    long TenantsWithApplicableQuota,
    long TenantsWithoutApplicableQuota,
    long TotalEffectiveMaxActiveAccounts,
    IReadOnlyList<PlanContractedCapacityDto> ByPlan,
    IReadOnlyList<TenantContractedCapacityDto> Tenants);

public sealed record PlatformContractedCapacityEnvelopeDto(
    string KpiKey,
    string Status,
    PlatformContractedCapacityDataDto? Data,
    string EvaluatedAt);
