namespace Saas.Bi.Api.Integrations.Identity;

public sealed record TenantEnabledAccountsDto(
    Guid TenantId,
    long EnabledAccounts);

public sealed record IdentityEnabledAccountsDataDto(
    long TotalEnabledAccounts,
    IReadOnlyList<TenantEnabledAccountsDto> ByTenant);

public sealed record IdentityEnabledAccountsEnvelopeDto(
    string KpiKey,
    string Status,
    IdentityEnabledAccountsDataDto? Data,
    ProviderCoverageDto Coverage,
    string EvaluatedAtGmt6,
    string? Reason);
